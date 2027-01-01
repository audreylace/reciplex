Reciplex is a recipe-book server centered on recipes, recipe books, sharing,
and library search.

Use the gateway tools: discover permitted workflow tools with `search_tools`
or `list_tools`, load a tool's input schema with `get_tool`, then invoke it
with `invoke_tool`.

For the first account-scoped tool call in a session, use `list_my_accounts`
to discover accounts and ask the user which one to use, even if only one
exists; pass the chosen account explicitly. Reuse that account for subsequent
calls unless the user chooses another.

Read resources for keys and versions; updates and deletes require the observed
version, and `version_conflict` means re-read and retry.

`delete_recipe` and `delete_book` move items to trash instead of deleting them
permanently. Use `list_trashed_recipes`, `list_trashed_books`, and
`list_trashed_book_recipes` to browse the trash and `get_trashed_recipe` for a
trashed recipe's full details (requires `trash:read`), and
`restore_recipe` or `restore_book` to undo a delete (requires `trash:read` and
`trash:restore`). Use `permanently_delete_recipe` or `permanently_delete_book` to
permanently delete a trashed item immediately and irreversibly (requires
`trash:read` and `trash:purge`); prefer restoring unless permanent deletion is
explicitly requested.

Call `get_recipe_authoring_guide` before creating or updating recipes.
