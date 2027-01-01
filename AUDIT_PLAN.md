# Content History Plan

Status: proposed

## Goal

Keep recent versions of recipes, books, user records, and book access entries so that data lost to an edit or deletion can be inspected and manually recovered.

History is a journal of retired records. It does not participate in editing, searching, sharing, or the trash/delete workflow. Those records retain their own lifecycle, and history only learns about state changes when they happen.

The primary use is manual recovery by an operator: finding the last good version and using its snapshot to bring the content back. History is therefore retained and left untouched by normal account and content lifecycles until it expires. Read queries keep the model usable from a future history UI, but no UI or automated restore is part of this work.

## Non-goals

- Full-text search over old recipe content. History supports lookup by entity, book, actor, operation, and date only.
- Providing a complete security audit log. Book access entries are included because they are recoverable records, but ownership changes and the book share key are not captured. Activities that do not retire a record, such as merely viewing content, are also outside this history.
- Keeping history indefinitely. Entries expire 30 days after the content stopped being current.
- Recovering content automatically from the trash. Trash and history remain separate features.
- Preventing a failed history write from failing the edit or deletion it describes. That is discussed below as an explicit consequence.

## Stable identity

History cannot use the existing numeric IDs as identity. SQLite may reuse an ID after the row holding it is purged, which would attach a new recipe to an old recipe's history.

Add an immutable GUID history key to:

- `Recipes`
- `RecipeBooks`
- `Users` (so actors have an identity that survives deletion)
- `RecipeBookAccessEntries` (a grant is removed and recreated independently of another grant between the same user and book)

The keys are unique and non-null on the live tables. Existing rows receive generated keys in the migration. Numeric IDs stay in use everywhere else.

The keys are identity only. They are not added as foreign keys to history.

## History storage

Add one append-only table, `HistoryEntries`.

| Column | Type / meaning |
| --- | --- |
| `Id` | Integer primary key. Never reused. |
| `EntityKind` | Recipe, book, user, or book access entry. |
| `EntityKey` | Stable key of the record whose version this is. |
| `BookKey` | Stable key of the book involved. Null for user entries. |
| `OwnerKey` | Stable key of the book owner known when the entry was recorded. Null for user entries. |
| `RetiredAt` | Unix time when this version stopped being current. |
| `Cause` | Edited, deleted directly, or removed because its book or user was deleted. |
| `ActorKind` | User or system. |
| `ActorKey` | User key when a user acted; null for system work. |
| `OperationKey` | Groups entries written together by one capture operation. |
| `SnapshotVersion` | Version of the JSON snapshot format. |
| `SnapshotJson` | The retired content. |

There are no foreign keys, navigations, uniqueness constraints across entities, or rows representing relationships. An operation, actor, book, or user mentioned by an entry need not still exist. `OperationKey` groups rows written by one capture transaction; it does not promise that every effect of a larger user action shares it.

`Id` must be allocated with SQLite `AUTOINCREMENT` (or an equivalent non-reused key), since cleanup deletes rows from the same table.

Indexes:

- `(EntityKey, RetiredAt)` — versions of one recipe or book.
- `(BookKey, RetiredAt)` — versions of everything that belonged to a book.
- `(OperationKey)` — entries written together.
- `(ActorKey, RetiredAt)` — actions by a user.
- `(RetiredAt)` — expiry.

`OwnerKey` is an authorization hint, not a permission record. It is rechecked against the current system before being trusted; see access below.

### Snapshot contents

`SnapshotJson` contains only the content and logical identity needed to display or recover the version:

- entity kind and history key;
- containing book key for a recipe, owner key for a book;
- name and short description for content;
- details, for a recipe;
- display name, authority, and subject, for a user;
- book key, user key, permission flags, and review state, for a book access entry;
- created and last-modified times.

A user snapshot contains the identity mapping as well as the display name because restoring the record without its authority and subject would not restore the same login identity. Those fields are sensitive even though they are not credentials, so user snapshots are available only to the same manual recovery capability as the rest of history. If user history is ever exposed in an interface, it needs its own access rule; it must not reuse the book-sharing rules.

An access-entry snapshot contains its book and user as plain keys. It does not contain either live row. This lets the grant be inspected or manually recreated without making the history row part of the book or user's foreign-key graph.

It excludes numeric IDs, concurrency tags, deletion flags and poll state, search-export status, and book share keys. Those describe live operations or credentials that should not be replayed by recovering a record.

The JSON is opaque to the database. Nothing queries any field inside it. Snapshots are read only to render, compare, or recover a version.

## What gets recorded

An entry describes a state that has just been replaced or removed. The current state stays in the live table and is not duplicated into history.

- An edit records the version that existed before the successful edit.
- A deletion records the final version, at the point the entity becomes deleted from the user's perspective. This includes a user record entering account deletion.
- A no-op edit that leaves the record unchanged records nothing.
- Internal updates such as search-extraction status, deletion polling, and physical purging record nothing.

A recipe removed because its book is being deleted is recorded when that recipe is actually queued for deletion by the worker, not when the book is purged. The book's own deletion was already recorded when it was put in the trash. Because these happen at different times, the book entry can name the user who requested deletion while the recipe entries have system as actor and `Cause = BookDeleted`. They still share the book key; they do not rely on a shared operation key.

## Recording a change

Writing the entry and changing the live state happen in one database transaction:

1. Read and validate the current version.
2. Insert its history entry.
3. Apply the edit or deletion.
4. Commit.

A concurrency conflict, validation failure, or rolled-back operation therefore leaves no entry, and a committed operation cannot exist without its recovery point. The retry that eventually succeeds records the version it actually replaces.

This cannot be done with an EF `SaveChanges` interceptor alone. Several bulk operations use `ExecuteUpdateAsync`/`ExecuteDeleteAsync`, and an interceptor has no actor or reason. Capture is attached explicitly to the logical mutations in the recipe and book services. Bulk paths need to select the affected versions and guard the update with the same concurrency condition inside a transaction, rather than recording whatever was read before an unguarded update.

If history storage fails, the content mutation fails with it. Recording after the commit would avoid that availability dependency but would allow an edit or deletion to succeed without the recovery point that motivated the feature. This is intentional.

Physical purge never records anything. By the time the trash worker reaches it, the last content version was already captured at deletion and must not depend on that worker still running soon.

## No lifecycle cleanup

Deleting a user records that user's final version, just as deleting a recipe or book does. After that, account cleanup, book deletion, access changes, and content purging never read, rewrite, redact, or delete existing history. There is no cleanup hook for them. Entries refer to user, book, and owner keys as plain historical values, so those rows may be gone while the entry remains. An actor that no longer resolves is shown as an unknown or deleted account by whoever consumes the history.

History is removed only by age-based expiry. This is an explicit consequence of history being a recovery record rather than part of the user-facing data model.

## Expiry

A separate background service removes entries where `RetiredAt` is older than the configured retention period (30 days by default). It runs independently of the trash workers and in small batches:

```sql
DELETE FROM HistoryEntries
WHERE Id IN (
    SELECT Id
    FROM HistoryEntries
    WHERE RetiredAt < @cutoff
    ORDER BY RetiredAt
    LIMIT 1000
);
```

It repeats until a batch deletes nothing. Each batch is its own transaction, so cleanup does not hold SQLite's write lock for the whole backlog. Failure is safe to ignore until the next run. Two instances running cleanup at once are harmless.

Only expired rows are deleted, so this cannot race with a new capture. SQLite reuses freed pages; cleanup does not run `VACUUM`, which would rewrite the whole database and cause much more disruption.

Retention begins when a version stops being current, not when its recipe or book was created. An entry can therefore expire while a deleted entity is still waiting in the trash.

## Reading and access

The database layer provides lookups by entity key, book key, operation, actor, and retired time, ordered by retirement. These return metadata separately from the parsed snapshot so callers can list versions without deserializing every payload.

For manual recovery, reading snapshots is an operator capability and is not limited by the user's current access to a recipe or book. The rule below applies only if history is later exposed through an application-facing API or UI.

When exposed to users, visibility follows current access, not access at the time of the version:

- History for content in an existing book is visible to someone who can currently view that book. A collaborator added later can see earlier versions.
- Once a book no longer exists, only its owner can see its history. An old grant cannot unlock history.
- The actor and owner keys in entries are identity hints only. Authorization always resolves against current users and books when they exist.

User entries have no equivalent owner and remain part of the operator-only recovery view. Giving users access to their own account history would be a separate feature.

This avoids storing an ACL snapshot for every version. The trade-off is that history does not preserve who was allowed to see a version when it was current.

## Recovery

The first implementation stops at reading snapshots. Recovery is performed manually from them, so it does not need an automated restore endpoint.

If a restore operation is added later, it should create a new live row rather than revive the old numeric ID:

- The restored row keeps the retired entity's history key, but gets a new numeric ID.
- It targets a book and owner chosen in the current system.
- It does not restore share keys or access grants.
- A restored user retains its authority and subject, but only after checking that no current user already uses that identity mapping.
- Restore is refused while another live row already uses that history key.
- Further edits to the restored row continue the same history.

This is why snapshots contain logical keys but not current operational fields. It also gives a future history panel a natural way to treat recovery as another change.

## Implementation order

1. Add stable keys to recipes, books, and users, with a migration that fills them for existing rows.
2. Add `HistoryEntries`, its indexes, and the snapshot model and serializer.
3. Add a transactional recorder used by the recipe edit/delete and book edit/delete paths, including bulk paths.
4. Capture recipe retirement by the book-deletion worker, and add read queries for a future UI.
5. Add the independent expiry service.
6. Add restore only as a separate change.

Tests belong in `Tests.Reciplex.Server.Database` and should cover:

- successful edit and delete record the exact previous/final content;
- conflicts and rolled-back writes record nothing;
- bulk deletion records the rows actually affected;
- deleting or purging a book, recipe, or user never changes or deletes history;
- cleanup removes only expired rows, in bounded batches, and leaves live data alone;
- ID reuse and a later restore remain distinct through the stable keys;
- history lookup applies current book access and does not let old grants authorize access.

## Decisions still open

- If history is exposed to users, whether it should remain visible to new collaborators (current-access model) or preserve who could see each version. The plan recommends current access. This does not affect manual recovery.
- Whether changing sharing settings or ownership should count as a book change. The plan initially records content and lifecycle only.
- Whether the availability consequence of atomic capture is acceptable for every mutation path.
