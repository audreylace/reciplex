# Reciplex Recipe Authoring Guide

This guide explains how to write a Reciplex recipe, especially the `details` field. Read it before creating or updating a recipe.

## Authoring Workflow

- Recipes live in a book. Use the gateway tools (`search_tools`, `get_tool`, `invoke_tool`) to find and inspect the available recipe workflow tools and their schemas.
- Before creating a recipe, check whether a similar recipe already exists in the target book.
- `create_recipe` requires `bookKey`, `name` (1-128 characters), `shortDescription` (0-256 characters), and `details` (Markdown, up to 1048576 characters). `shortDescription` is a concise summary used in lists and search; put full instructions in `details`.
- `update_recipe` requires the recipe's current `recipeKey` and `version`. Only send the fields you want to change; omitted fields are preserved. Re-read the recipe before editing if another change may have occurred, and never invent a version.
- Prefer a simple, readable structure in `details`, for example `## Ingredients`, `## Tools`, and `## Instructions`.
- Write ingredient and tool expressions in ordinary Markdown text or list items. Do not put expressions in inline code (backticks) or fenced code blocks: expressions inside code are displayed literally and do not populate the ingredient or tool lists.
- Keep each expression on one line with balanced `((` and `))`.

## Ingredient Syntax

Ingredients use the `i` command (or the alias `ingredient`) inside `(( ... ))`:

`(( i [identifier] [amount] [unit] "<name>" ["<inline text>"] ))`

- `amount` is an integer (`2`), decimal (`0.5`), or fraction (`1/2`).
- `unit` is a word without spaces (letters and digits only), or a quoted string when it contains spaces or other characters. Use the quoted unit `"-"` when there is no unit.
- `"<name>"` is the ingredient name shown in the ingredient list. A second quoted string sets custom inline text; it only changes how the ingredient renders inside the recipe text and does not change the ingredient list.
- An optional `identifier` may be placed first. It must be unquoted, contain only letters and digits, and start with a letter. Identifiers let you define an ingredient once and reference it later.
- Ingredients with the same name and unit are automatically combined and their amounts are summed. To refer to an ingredient later without adding more, reuse its identifier without an amount instead of repeating the full definition.

Examples:

- `(( i 1/2 "cup" "milk" ))` -> 1/2 cup of milk
- `(( i 2 "-" "oranges" ))` -> 2 oranges (unitless)
- `(( i "soy sauce" ))` -> soy sauce with no amount
- `(( i 1/2 "cup" "milk" "mustard" ))` -> lists 1/2 cup of milk, but renders inline as "mustard"
- `(( i SauceForRice 0.5 tbsp "soy sauce" ))` -> defines an identified ingredient; later `(( i SauceForRice ))` renders the same ingredient without adding another amount
- `(( i "I can't believe its not soy sauce" "special ""soy"" sauce" ))` -> literal double quotes inside quoted text are doubled as `""`

## Tool Syntax

Tools use the `t` command (or `tool`) inside `(( ... ))`:

`(( t [identifier] [size amount] [size unit] "<name>" ["<inline text>"] ))`

- Optional `size amount` and `size unit` describe the tool's capacity, such as `3 "cup"` in `(( t 3 "cup" "pot" ))`.
- `"<name>"` is the tool name. A second quoted string sets custom inline text.
- Use the `tQ` command (aliases `tq`, `tquantity`, `toolQuantity`) to specify how many of a tool are needed. The quantity comes first, before the optional size:

`(( tQ [identifier] <quantity> [size amount] [size unit] "<name>" ["<inline text>"] ))`

- Tools with the same name, size, and unit are combined. Use an identifier to define a tool once, then reference it with `t` without repeating the quantity, for example `(( t Spoons ))`.

Examples:

- `(( t 3 "cup" "pot" ))` -> a 3 cup pot
- `(( t "blender" ))` -> a blender
- `(( t "blender" "large blender" ))` -> renders inline as "large blender"
- `(( tQ 6 1 "cup" "pot" ))` -> 6 one-cup pots
- `(( tQ 6 "spoons" ))` -> 6 spoons
- `(( tQ Spoons 6 "spoons" ))` -> defines an identified tool; later `(( t Spoons ))` references it without adding another quantity
- `(( t "the tool name" "the ""tool"" sauce" ))` -> literal double quotes inside quoted text are doubled as `""`

## Literal Text Command

The `e` command (or `echo`) renders one quoted string as ordinary text without adding an ingredient or tool:

`(( e "text" ))`

Use it for literal text that needs the expression wrapper, such as content containing syntax-like characters.

## Complete Example

Markdown for `details`:

```markdown
## Ingredients

- (( i Milk 1/2 "cup" "milk" ))
- (( i Oranges 2 "-" "oranges" ))
- (( i SoySauce 0.5 tbsp "soy sauce" ))

## Tools

- (( t Pot 3 "cup" "pot" ))
- (( tQ Spoons 6 "spoons" ))

## Instructions

1. Pour (( i Milk )) into the (( t Pot )).
2. Add (( i Oranges )) and stir with the (( t Spoons )).
3. Season with (( i SoySauce )).
```

## Validation Notes

The server accepts the recipe text as authored; the client parses expressions when the recipe is displayed. Use the forms above exactly, keep quoted strings closed, and avoid expressions inside code formatting. If an expression does not match the syntax, it will not produce the intended ingredient or tool list entry.
