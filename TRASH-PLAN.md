# Trash Can Plan (Database Layer)

The central idea is to split **three things that are currently conflated**: "user wants this gone", "the parent book is gone", and "the index document is gone".

## 1. Trash State Model

Don't keep one `IsDeleted` that means both "user trashed it" and "book trashed it". Give recipes two independent trash timestamps, propagate book state into the recipes, and materialize the effective state in an indexed boolean so hot queries stay one-predicate.

### `RecipeDbObject`

- `UserTrashedTime`, `UserPurgeAfter` — set by recipe trash / permanent delete
- `BookTrashedTime` — written when the owning book is trashed, cleared when the book is restored
- `IsTrashed` — materialized effective state, true when `UserTrashedTime != null || BookTrashedTime != null`

### `RecipeBookDbObject`

- Replace `IsDeleted` / `DeletedTime` with `TrashedTime`, `PurgeAfter`
- Trashing a book bulk-sets `BookTrashedTime` on every recipe in it; restoring clears only `BookTrashedTime`
- A recipe with both set stays trashed after a book restore — that's the user-vs-book distinction falling out naturally

### Effective state and indexes

Yes — recipes get an effective `IsTrashed` bool instead of making every query check two nullable columns. Every write path sets it in the same `UPDATE` statement as the timestamps, and a database check constraint enforces `IsTrashed = (UserTrashedTime IS NOT NULL OR BookTrashedTime IS NOT NULL)` so any code path that forgets fails the transaction rather than silently drifting. Books don't need a bool: `TrashedTime IS NOT NULL` is a single indexed column already, so book queries use that directly.

Queries keep using one extension like the current `NotDeleted()`; `NotTrashed()` becomes `!recipe.IsTrashed` for recipes and `TrashedTime == null` for books. `PurgeAfter` / `UserPurgeAfter` are stored rather than derived from config so changing retention doesn't move existing deadlines, and "delete forever" is just setting the deadline to now.

Indexes are shaped around the trash screens and the purge worker rather than around a low-selectivity boolean alone:

- **Recipes**
  - `(RecipeBookFk, IsTrashed)` — book-scoped active queries and book trash/restore propagation
  - partial `(UserTrashedTime, Id)` where `IsTrashed = 1 AND UserTrashedTime IS NOT NULL` — top-level trash listing (individually trashed recipes, newest first, paged by id)
  - partial `(UserPurgeAfter)` where `IsTrashed = 1 AND UserPurgeAfter IS NOT NULL` — purge worker's due-recipe scan
- **Books**
  - partial `(OwnerFk)` where `TrashedTime IS NOT NULL` — owner's trash list
  - partial `(PurgeAfter)` where `TrashedTime IS NOT NULL` — purge worker's due-book scan; replaces the old `(IsDeleted, NextDeletePoll)` index
- **Queue readiness:** every purgeable item has an indexed expiry deadline. Individually trashed recipes are queued by `UserPurgeAfter`; trashed books by `PurgeAfter`. Recipes trashed only because their book is trashed are purged by the book worker when the book expires, so they don't need a separate per-recipe deadline index. The workers are the queue today (claim by deadline, recheck state/index status, retry with backoff). If a dedicated purge queue table is added later, the trashing transaction can enqueue `(kind, entity id, PurgeAfter)` from the same data and these indexed deadlines still serve as the reconciliation source for missed or stale queue rows. Never scan purge candidates by recomputing `TrashedTime + retention`.

Trash actions propagate in the DB transaction, not lazily:

| Action | Recipe rows | Trackers |
|---|---|---|
| Trash recipe | `UserTrashedTime`, `UserPurgeAfter` | → `PendingDelete` |
| Trash book | book + all recipes `BookTrashedTime` | book + all recipes → `PendingDelete` |
| Restore recipe | clear `User*`; if book still trashed, a naive clear would hide book state, so leave `BookTrashedTime` and recompute effective state | active → `PendingExtraction`, still trashed stays `PendingDelete` |
| Restore book | clear `BookTrashedTime` only | book + now-active recipes → `PendingExtraction`; user-trashed ones untouched |

An important consequence: recipes trashed only because of their book expire with the book, not on their own individual timer. A user-trashed recipe expires on its own timer. Permanent recipe delete sets its `PurgeAfter` to now.

## 2. Search Sync: Partial Deletion

The blocker is that `PendingDelete` means both "remove from Meilisearch" and "row is disposable". Split the lifecycle:

```
PendingExtraction ──▶ Extracted ──▶ PendingDelete ──▶ Deleted
        ▲                                                 │
        └──────────────── restore ────────────────────────┘
```

- Add `SearchExtractionStatus.Deleted`: document is known absent from the index, but the tracker row is retained because the entity still exists in trash.
- `FinishRowsDeletionAsync` transitions to `Deleted` and clears lease/retry data instead of deleting tracker rows.
- Restore flips `Deleted`/`PendingDelete` → `PendingExtraction`, resets retry state, and signals extraction. Tracker rows outlive every trash/restore cycle and are deleted only when the entity itself is finally purged.
- Extraction success already guards on `ExtractionStatus == PendingExtraction`, so an in-flight upsert can't resurrect a trashed doc. Deletion needs the mirror guard: if the row changed while leased (restore happened mid-delete), the delete task must release the lease rather than mark `Deleted`; the exporter then re-upserts. Leases should not be cleared at restore time — let the in-flight operation finish and have its completion step release a no-longer-matching row.
- Stop deleting tracker rows on max delete retries. Failures here are search outages, and deleting the row would break restore and let purge run with a stale document. Keep retrying with capped backoff. Same for `PurgeAllRowsMarkedForDeletionAsync` when search is disabled: transition to `Deleted` (or leave pending) rather than dropping rows.
- Make cross-sync bidirectional and cover books too: compare the effective trash predicate against tracker status, flag trashed→`PendingDelete`, flag active→`PendingExtraction` when the row is `PendingDelete`/`Deleted`. It stays as the safety net for lost signals and races. Startup reset/`--reset-search-export` also has to use the effective trash predicate and keep trashed rows going to `PendingDelete` so stale docs are actually removed.

No changes are needed to search queries or the index document shape — trashed items simply aren't in the index.

## 3. Service API

Mutations belong with their owners, reading belongs somewhere that can compose one page:

- `IRecipesService`: change `QueueRecipeDeleteAsync` to trash semantics; add `RestoreRecipeAsync`, `PermanentlyDeleteRecipeAsync`
- `IRecipeBooksService`: same for `QueueRecipeBookDeleteAsync`, add `RestoreRecipeBookAsync`, `PermanentlyDeleteRecipeBookAsync`
- New `TrashDomain` / `ITrashService` for the read side:
  - `ListTrashedRecipeBooksAsync(userId, paging)` — books owned by the user, with trash time, purge-after, recipe count
  - `ListTrashedRecipesAsync(userId, paging)` — the top-level recipe list: only individually trashed recipes in non-trashed books that the user can edit, with book id/name, trash time, purge-after
  - `ListRecipesInTrashedBookAsync(userId, bookId, paging)` — expansion query for one trashed book. Returns its recipes with name/description, book id, whether the recipe was individually trashed, and effective purge-after (own `UserPurgeAfter` if set, otherwise the book's `PurgeAfter`). Only valid while the book is trashed and the caller owns it.
  - Recipes inside a trashed book are hidden from the top-level list by default and shown only when the book is expanded, so they don't duplicate the book entry or turn the flat list into a mixed parent/child stream. The book row carries the recipe count; expansion is an on-demand paged query rather than eagerly loading every trashed book's recipes.
- Permissions and concurrency tags:
  - Individually trashed recipes in active books are visible to anyone with edit access (`MayEditBook`), since recipe trash is global and shared editors can trash recipes. They can restore those recipes.
  - Trashed-book contents and book trash/restore/permanent delete stay owner-only (`MayDeleteBook`), as today; shared editors don't get access to a book after it enters trash.
  - Only the book owner can permanently delete a trashed recipe (`OwnsBook`). Permanent delete is not granted by shared edit access; this also applies to a recipe viewed inside an expanded trashed book.
  - Restoring a recipe whose book is trashed should clear its user-trash flag and leave it effectively trashed; I wouldn't reject it, but it should be a deliberate rule. In an expanded trashed book, recovery is primarily the book-level restore; an individually trashed recipe restored there simply loses its own trash flag and reappears when the book is restored.

## 4. Workers and Lifecycle

- **Book worker** stops being part of the trash path. Trash/restore does the propagation immediately; the worker only purges books where `PurgeAfter <= now`, all recipe/book trackers are in `Deleted`, and no recipes remain. It keeps the existing retry/backoff and concurrency guard, and restore cancels the purge by clearing trash fields and bumping the token.
- **Recipe worker** purges recipes where `UserPurgeAfter <= now`, not book-trashed only, and the tracker is `Deleted` (or absent). Recipe + tracker deletion happen in one transaction after confirming the entity is still trashed.
- **User deletion** must not wait out retention. When the user deletion worker queues the user's books, it should force permanent purge (`PurgeAfter = now`) so account deletion still converges.

## 5. Migration and Tests

- One migration replaces the recipe/book delete columns and backfills existing rows. For any existing deleted recipe, infer origin from the book: book deleted → `BookTrashedTime`; otherwise → `UserTrashedTime`. Backfill `IsTrashed` from the mapped timestamps, add the check constraint and partial indexes, and set `PurgeAfter` / `UserPurgeAfter` to `now` for pre-existing deletions so old pending deletes don't suddenly gain a retention grace period.
- Backfill missing tracker rows for entities that still exist (deleted rows whose tracker was already dropped) as `Deleted`, so they're restorable.
- Test the state machine rather than individual queries: book trash/restore preserving user-trashed recipes, recipe restore under a trashed book, tracker transitions including restore-during-in-flight-delete, bidirectional cross-sync, purge blocked while the index doc still exists, retention vs permanent delete, and user deletion bypassing retention.

## 6. Scope Access

The trash can is a recovery boundary, so trash management is separately scoped from ordinary book/recipe mutations. That way an agent holding `books:write` can move things to trash but can't empty it, permanently destroy items, or even enumerate what's in it unless explicitly granted the trash scopes.

New scopes in `Reciplex.Server.AccessControl/Scopes.cs`, split by action so restore and permanent delete are independently grantable:

- `TrashRead = "trash:read"` — list/read trashed books and recipes
- `TrashRestore = "trash:restore"` — restore trashed items
- `TrashPurge = "trash:purge"` — permanently delete trashed items (the point-of-no-return action)

An agent can be granted read+restore without purge, or read+purge without restore; the two destructive levels don't imply each other. Restore is the undo path for an agent that was allowed to trash something (`books:write`) and then changes its mind, so restore should be independently grantable to agents. Permanent delete is a separate, much higher-risk grant and does not come along for the ride. All three scopes go into `Scopes.Supported` so `ProtectedResourceMetadataEndpoint` advertises them to OAuth clients, and into `Scopes.BrowserSession` so the first-party browser session can use the future trash page. The PocketID setup guide's API resource permission table and browser client grant need the three new entries too (its "seven domain permissions" count becomes ten).

Enforcement matrix:

| Operation | Required scope(s) | Notes |
|---|---|---|
| Move recipe/book to trash (existing delete endpoints) | `books:write` (unchanged) | This is the everyday delete path and stays recoverable. It is deliberately not gated by trash scopes. |
| List/read trashed books and recipes, including expanded trashed-book contents | `trash:read` | Includes purge-after metadata. |
| Restore recipe/book | `trash:read` + `trash:restore` | Still subject to the ownership/edit checks in section 3. Matches the existing convention where mutating endpoints also require the read scope. |
| Permanently delete recipe/book | `trash:read` + `trash:purge` | Still owner-only at the domain level. Without this scope an agent cannot cross the point of no return. |

Enforcement lives at the transport boundary, not in the database services:

- **HTTP controllers:** use `ControllerAccessExtensions`/`RequestHasAccessToUserKey` with the required scope(s) so a missing scope produces the existing `insufficient_scope` challenge with the required scopes in `WWW-Authenticate`.
- **MCP:** add a `TrashTools` class with `[RequireMcpScope(...)]` for listing (`TrashRead`) and restoring (`TrashRead` + `TrashRestore`), and register a `Trash` category in `McpToolCategories` (including `All`, `IsKnown`, `GetSummary`). Because the catalog filters tools through authorization, clients without a given scope won't see the corresponding tools in discovery. Permanent delete is not exposed as an MCP tool at all — `trash:purge` is enforced on the HTTP endpoints only, so an agent can undo its own mistake via restore but has no tool for crossing the point of no return. If a purge tool is ever added, it must carry `[RequireMcpScope(Scopes.TrashRead, Scopes.TrashPurge)]`.
- **Background workers:** retention purge is system-initiated, not a user call, so it requires no scope.
- **Domain checks remain in force:** scopes are an additional gate, never a replacement for `MayEditBook` / `OwnsBook` / `MayDeleteBook`. A caller needs both the right scope and the right relationship to the item.

Test coverage: `Scopes.Supported` includes the new scopes and metadata advertises them; browser session includes them; controller tests assert each trash endpoint fails with a missing-scope challenge naming the expected scopes; MCP tests assert list/restore tools are hidden from the catalog without their required scopes, restore rejects a caller holding only read, and no permanent-delete MCP tool exists.

## Open Questions

1. **Retention default** — I'd make it config (`Reciplex:Trash:Retention`, default something like 30 days).
2. **Search approach** — I'm recommending physical removal plus a retained `Deleted` tracker row (queries unchanged). The alternative is keeping tombstones in Meilisearch with a `trashed` field and filtering every search. I think the retained-row model avoids touching search queries and matches the "partial deletion" gap you called out, but it's the most invasive part of this plan.
