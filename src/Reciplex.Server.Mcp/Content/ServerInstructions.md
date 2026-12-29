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

Call `get_recipe_authoring_guide` before creating or updating recipes.
