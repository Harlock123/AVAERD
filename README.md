# AVAERD

Live entity-relationship diagrams of SQL Server, PostgreSQL and SQLite databases. Point it at a database and it
reads the catalogue (tables, views, columns, primary and unique keys, foreign keys, composite ones included) and
draws the schema in crow's-foot notation, laid out so relationships read left to right. It also finds the
relationships a legacy database never declared, works out how any two tables join, and exports the diagram as
SVG, PNG, Mermaid or a Markdown data dictionary. It runs on Windows, macOS and Linux as one self-contained
executable, and doubles as an MCP server so an AI agent can read and explain a schema.

![AVAERD showing the sample shop database with orders selected](docs/images/AVAERD-window.png)

## What it does

- **Reads the whole schema in a few catalogue queries.** SQL Server (`sys.*`), PostgreSQL (`pg_catalog`,
  `information_schema`) and SQLite (`pragma_*`). Never reads rows. SQLite files open read-only.
- **Draws it.** Each table is a box with its columns, keys (PK, FK, PF for both) and types; nullable columns in
  italics, views in grey. Each schema gets its own header colour.
- **Crow's-foot cardinality**, from the keys themselves: a crow's foot for "many", a bar for one-to-one (the
  child's key is unique), two bars for "exactly one" parent, a circle and a bar when the key may be empty.
- **Automatic layout.** Parents (lookups, referenced tables) on the left, children to their right; connected
  groups packed together, unrelated tables in a grid. A layer too tall for a wide-screen page (forty tables that
  all refer to MEMBER) wraps into several columns side by side, and lines that would cross a box detour along the
  gaps between rows instead. Lines are square-cornered and routed through the gaps
  between tables wherever they can be. *View › Arrange Automatically* (Ctrl+L) lays it out again.
- **Implied relationships.** Many databases leave foreign keys undeclared on purpose, so rows can be loaded in any
  order, but their column names still say how tables join: `MEMBER.ID` and `CLAIM.MEMBERID`, `MemberId` or
  `member_id`; `orders.customer_id` and `customers.customer_id`. *View › Show Implied Relationships* (Ctrl+I)
  draws them as dashed green lines, with green FK marks. A column counts when its type fits the other table's
  key (whole numbers, text or GUIDs), its name is the key's name or the table's name with a key ending (`ID`,
  `_id`, `_fk`, `No`, `_code`…), and only one table fits. Table names may carry a `tbl` prefix, a plural or a
  qualifier such as Main, Master, Info or Detail, so `memberID` finds `tblMemberMain.ID`; an exact name
  (`tblMember`) wins over a qualified one, and `tblMemberAddress` isn't mistaken for the member table. A table that
  declares no primary key still has one if it has a one-column unique key or a column called `ID` or named after
  it. They start hidden; a saved diagram remembers the setting. *View › Implied Relationship Colour* picks
  green, purple, magenta, blue or red (remembered between runs); implied lines keep that colour when their table
  is selected, so they never blend into the declared ones.
- **Themes.** *View › Theme* offers System (follows this computer: light or dark as the desktop is set, dark
  where it doesn't say) and the same dark and light palettes as AVASyntheticPatients: Dark, Nord, Dracula,
  Solarized, Monokai, Gruvbox, One Dark, Tokyo Night, Catppuccin, Sepia, Light and high-contrast ones. The
  window and the diagram follow it; SVG and PNG exports keep the white print look. The choice is remembered.
- **Explore.** Drag tables, pan, zoom about the pointer. Click a table to light up its relationships and see its
  columns, unique keys and what it refers to and what refers to it; click a relationship to go there. Filter
  the table list by table or column name, show and hide tables, or keep only the selected table's neighbours.
- **Join paths.** *Database › Find a Join Path* (Ctrl+J): the shortest chain of relationships between two
  tables, in either direction, and the `FROM … JOIN … ON …` SQL for it, quoted for the engine.
- **Three levels of detail:** all columns, keys only, or table names only.
- **Saved diagrams (`.erd`).** Positions, hidden tables and options, with a snapshot of the schema, so a diagram
  opens without the database. The connection is saved **without its password**. *Database › Refresh Schema*
  (F5) reads the database again, keeping your layout and placing new tables.
- **Export.** SVG and PNG (exactly what's on screen), a Mermaid `erDiagram` (GitHub, GitLab and many wikis draw
  it; *File › Copy as Mermaid*), and a Markdown data dictionary. Only the visible tables are exported.
- **Undo and redo** for moving, arranging, hiding and options.

![The sample database with keys only](docs/images/AVAERD-keys.png)

![A legacy database that declares no keys, with its implied relationships shown](docs/images/AVAERD-implied.png)

## Getting it

Download the build for your platform from [Releases](https://github.com/Harlock123/AVAERD/releases): Windows,
macOS and Linux on Intel/AMD and ARM. Unzip or untar it and run `AVAERD` (`AVAERD.exe` on Windows). Nothing to
install; .NET is inside.

`AVAERD FILE` opens a saved diagram or a SQLite database straight away. Try `samples/shop.db`, a made-up shop
with composite keys, self-references, a one-to-one table, a view, a table with no primary key, and an audit log
whose keys were never declared.

## Connecting

*File › Connect to a Database* (Ctrl+Shift+O) takes the engine and builds the connection string: for SQL Server
it finds servers on the network and offers Windows or SQL authentication; PostgreSQL takes host[:port], user and
password; SQLite takes a file. *File › Open a SQLite File* skips the dialog. The connection string can be edited
by hand.

## AI agents (MCP)

AVAERD is also a [Model Context Protocol](https://modelcontextprotocol.io) server, with no window:

```bash
AVAERD --mcp [--root FOLDER]
claude mcp add avaerd -- /path/to/AVAERD --mcp        # Claude Code
```

| Tool | What it does |
|---|---|
| `open_database` | Reads a database's structure from an engine and a connection string |
| `open_file` | Opens a SQLite file or a saved `.erd` from the working folder |
| `schema_overview` | Counts, the most-referred-to tables, tables without a primary key or any relationship, likely missing keys |
| `list_tables` | Tables and views, optionally filtered by table or column name |
| `describe_table` | Columns, keys, unique keys, and relationships in and out |
| `list_relationships` | Every relationship, or one table's, with cardinality and whether it's declared |
| `find_join_path` | How two tables join, and the SQL |
| `get_mermaid` | A Mermaid diagram of some or all tables, to show inline |
| `export_diagram` | Writes `.svg`, `.mmd`, `.md` or `.erd` for some or all tables |

It reads structure only, never rows, and reads and writes files only inside the working folder (`--root`, the
current folder by default).

## Building

Needs the .NET 10 SDK.

```bash
dotnet build AVAERD.sln
dotnet test AVAERD.sln                      # SQLite always; PostgreSQL and SQL Server when given a server
dotnet run --project AVAERD -- samples/shop.db
```

The PostgreSQL and SQL Server tests run when `AVAERD_TEST_POSTGRES` and `AVAERD_TEST_SQLSERVER` hold connection
strings (each run makes its own schema or database and drops it). For example, with throwaway containers:

```bash
podman run -d --rm --name erd-pg -e POSTGRES_PASSWORD=Erd_test_123 -p 55432:5432 postgres:16-alpine
podman run -d --rm --name erd-sql -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD=Erd_test_123 -p 51433:1433 mcr.microsoft.com/mssql/server:2022-latest
AVAERD_TEST_POSTGRES="Host=localhost;Port=55432;Username=postgres;Password=Erd_test_123;Database=postgres" \
AVAERD_TEST_SQLSERVER="Server=localhost,51433;User ID=sa;Password=Erd_test_123;TrustServerCertificate=True" \
dotnet test AVAERD.sln
```

`AVAERD_SHOTS=folder dotnet test --filter RenderTests` saves the README's pictures.

Every push to `main` builds and tests, then publishes self-contained single-file builds for win-x64, win-x86,
win-arm64, linux-x64, linux-arm64, linux-arm, osx-x64 and osx-arm64 to the rolling *latest* pre-release; a `v*`
tag makes a proper release.

## Project structure

```
AVAERD/
  Model/        Schema (tables, columns, keys, relationships), SchemaReader (the three catalogues),
                Inference (implied relationships), JoinPath, Db (connections)
  Diagram/      ErdDiagram (positions, hidden tables, options, .erd files), Metrics, AutoLayout,
                Scene (shapes, crow's feet) and Router (lines), ErdCanvas and SceneRenderer (Avalonia)
  Export/       SVG, Mermaid and Markdown
  Mcp/          The MCP server and its tools
  MainWindow, ConnectionStringDialog, Dialogs (message, question, join path)
samples/        shop.sql and legacy.sql (no declared keys), and the .db files they build
tests/          xUnit v3: the sample schema, layout, routing, exports, files, MCP, the window, both servers
```

## License

MIT. © 2026 Lonnie Watson.
