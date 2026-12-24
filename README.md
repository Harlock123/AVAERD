# AVAERD

Live entity-relationship diagrams of SQL Server, PostgreSQL and SQLite databases. Point it at a database and it
reads the catalogue (tables, views, columns, primary and unique keys, foreign keys, composite ones included) and
draws the schema in crow's-foot notation, laid out so relationships read left to right. It also finds the
relationships a legacy database never declared, works out how any two tables join, and exports the diagram as
SVG, PNG, Mermaid or a Markdown data dictionary. It runs on Windows, macOS and Linux as one self-contained
executable, and doubles as an MCP server so an AI agent can read and explain a schema.

![AVAERD showing the sample shop database](docs/manual/images/window.png)

📖 **User guide:** [PDF](docs/manual/AVAERD-User-Guide.pdf) · [Word](docs/manual/AVAERD-User-Guide.docx): every feature, step by step, with pictures.

## Features

### Reads the schema, never the data

SQL Server (`sys.*`), PostgreSQL (`pg_catalog`, `information_schema`) and SQLite (`pragma_*`): tables, views,
columns, primary and unique keys and foreign keys, composite ones included, in a few catalogue queries. It also
reads each table's indexes, the descriptions the database keeps for tables and columns (`MS_Description` on SQL
Server, `COMMENT ON` in PostgreSQL, `--` comments inside a SQLite `CREATE TABLE`), and about how many rows each table
has, from the database's statistics (`sys.partitions`, `pg_class.reltuples`, SQLite's `sqlite_stat1` after
`ANALYZE`). It never reads rows, opens SQLite files read-only, and never saves a password. *File › Connect to a Database*
(Ctrl+Shift+O) builds the connection string for each engine: for SQL Server it can browse the network for servers
and offers Windows or SQL authentication; **Refresh** lists the databases on the server.

| SQL Server | PostgreSQL | SQLite |
|---|---|---|
| ![Connecting to SQL Server](docs/manual/images/connect-sqlserver.png) | ![Connecting to PostgreSQL](docs/manual/images/connect-postgres.png) | ![Choosing a SQLite file](docs/manual/images/connect-sqlite.png) |

### Crow's-foot diagrams

Each table is a box with its columns, types and keys (PK, FK, PF for both, UK for a unique key another table refers
to, and IK, in the implied colour, for a column an implied relationship refers to that isn't declared a key); nullable columns in italics, views in
grey, and a header colour per schema. Cardinality comes from the keys themselves: a crow's foot for many, a bar for
one-to-one (the child's key is unique), two bars for exactly one parent, a circle and a bar when the key may be
empty. Each header shows the table's approximate row count ("~392K rows") when the statistics give one; *View › Show
Row Counts* turns them off. *Help › Reading the Diagram* explains it in the window.

![The sample shop as a diagram](docs/manual/images/export-png.png)

### Explore

Click a table to light up its relationships and see its columns, unique keys, what it refers to and what refers to
it; click a relationship to go there. Drag tables (they snap to a grid), pan, and zoom about the pointer. The
details panel also shows the table's description and row count, each column's description under its name, and the
table's indexes.

Rest the pointer on a line, declared or implied, and it lights up and a tip says what it joins: the two tables,
each child column paired with the parent column it refers to, whether the key is declared (with its name) or
implied, its cardinality, and, for an implied one, whether the two columns' types differ. SVG exports carry the same
text as each line's title, so a browser shows it on hover too.

![Hovering over the line from MEMBER_ADDRESS to MEMBER](docs/manual/images/link-tip-canvas.png)

Rest it on a table's header or a column the database describes and a tip shows the description:

![Hovering over orders.employee_id](docs/manual/images/column-tip-canvas.png)

| Choosing a table | Its details |
|---|---|
| ![orders chosen, its relationships lit up](docs/manual/images/selected-close-canvas.png) | ![The details panel](docs/manual/images/details.png) |

Filter the tables (Ctrl+F), show and hide them, or keep only the chosen table's neighbours. While the filter has
text, the diagram is just the listed tables that are ticked: *Arrange Automatically*, *Zoom to Fit* and exports use
only those, and *Show All* and *Hide All* change only those. Clearing the filter brings the rest back where they
were. Hidden tables are left out of exports too. The filter ignores case:

| Type | Lists |
|---|---|
| `member` | tables with `member` anywhere in the name |
| `order*`, `tbl*main`, `member_??` | tables whose whole name fits the pattern: `*` is any run of characters, `?` is one character |
| `dbo.tbl*` | with a dot, the name includes its schema |
| `col:memberid`, `col:*_id` | tables with a column that matches |

| Filter | Only Neighbours |
|---|---|
| ![Tables whose names start with order](docs/manual/images/tables-filter.png) | ![Only the neighbours of orders](docs/manual/images/neighbours.png) |

To diagram one corner of a big database, filter it and press Ctrl+L. Here `col:customer_id` keeps the tables with a
customer_id column, and *Arrange Automatically* lays out just those:

![The tables with a customer_id column, filtered and arranged](docs/manual/images/filter-arranged-crop.png)

### Three levels of detail

All columns, keys only, or table names only (*View* menu), with or without column types. Keys Only lists both ends
of every line, so a parent column an implied relationship points at (`tblMemberMain.ID`) stays in its box.

| Keys Only | Table Names Only |
|---|---|
| ![Keys only](docs/manual/images/keys-only.png) | ![Table names only](docs/manual/images/names-only.png) |

With implied relationships shown, Keys Only keeps both ends of each dashed line. In `legacy.db`, PROVIDER declares
no primary key, so `ProviderID`, which `CLAIM.ProviderID` is implied to refer to, is marked **IK** in the implied
colour, in its box and in the details panel:

![Keys Only on legacy.db: PROVIDER.ProviderID marked IK](docs/manual/images/implied-keys-only-crop.png)

### Automatic layout

Parents (lookups, referenced tables) on the left, children to their right; connected groups packed together,
unrelated tables in a grid. A column too tall for a wide screen wraps into several side by side, and lines that
would cross a box detour along the gaps between rows. *View › Arrange Automatically* (Ctrl+L).

![Fifty-four tables: forty that refer to tblMemberMain wrap into columns](docs/manual/images/wide.png)

### Implied relationships

Many databases leave foreign keys undeclared on purpose, so rows can be loaded in any order, but their column names
still say how tables join: `MEMBER.ID` and `CLAIM.MEMBERID`, `MemberId` or `member_id`; `tblMemberMain.ID` and
`memberID`. *View › Show Implied Relationships* (Ctrl+I) draws them as dashed lines in a colour of their own (green,
purple, magenta, blue or red, from *View › Implied Relationship Colour*), and they keep it when their table is
chosen, so they never blend into declared ones.

| As it opens: no declared keys | Ctrl+I: implied relationships shown |
|---|---|
| ![legacy.db with no lines](docs/manual/images/implied-off.png) | ![Implied relationships drawn in green](docs/manual/images/implied-close-canvas.png) |

A column counts when its type fits the other table's key (whole numbers, text or GUIDs), its name is the key's name
or the table's name with a key ending (`ID`, `_id`, `_fk`, `No`, `_code`…), and only one table fits. Table names
may carry a `tbl` prefix, a plural or a qualifier such as Main, Master, Info or Detail; an exact name wins over a
qualified one, and `tblMemberAddress` isn't mistaken for the member table. A table that declares no primary key
still has one if it has a one-column unique key or a column called `ID` or named after it. Ties are left out rather
than guessed.

Take what it finds, or review it: *View › Review Implied Relationships* (Ctrl+Shift+I) lists each one with its
types, ticked; untick the wrong ones. Turned-down relationships are left out of the diagram, exports, join paths and
scripts, saved with the diagram, and stay out after a refresh.

*Database › Script Real Keys from Implied* turns the kept ones into `ALTER TABLE … ADD CONSTRAINT … FOREIGN KEY`
statements for SQL Server (`WITH NOCHECK`) or PostgreSQL (`NOT VALID`), or *Check existing rows* to check them as
they go in, in a transaction. Where a parent column isn't declared a key, a unique key is added first. The script is
coloured by [SyntaxColorizer](https://github.com/Harlock123/SyntaxColorizer), with its linter's notes listed under it
(click one to go to its line), and can be edited, copied or saved as `.sql`. For SQLite, which can't add a key to an
existing table, it lists the clauses to rebuild each table with. AVAERD never runs it.

| Review | Script Real Keys from Implied |
|---|---|
| ![Reviewing implied relationships, one unticked](docs/manual/images/review-implied.png) | ![The key script, coloured, with its notes](docs/manual/images/script-keys.png) |

### Schema health

*Database › Check Schema Health* (Ctrl+Shift+H) checks the schema for what makes databases slow, inconsistent or
hard to follow, warnings first. Click a finding to show its table in the diagram (the window stays open beside it);
filter by table, column or code, or show only warnings or only notes; copy or save the report as Markdown.

| Code | Finds | |
|---|---|---|
| AV001 | A table with no primary key | Warning |
| AV002 | A foreign key (or implied relationship) with no index starting with its columns | Warning |
| AV003 | A key whose type differs from the column it refers to | Warning |
| AV004 | An implied relationship to a column that isn't unique | Warning |
| AV005 | Two indexes on the same columns | Note |
| AV006 | A foreign key that may be empty | Note |
| AV007 | A table with no relationships | Note |
| AV008 | One column name spelt several ways (`MemberId`, `member_id`, `MEMBERID`) | Note |

Implied relationships are checked when they're shown. A diagram saved by an older AVAERD has no indexes: refresh it
to check for unindexed keys.

![The health check on the sample shop](docs/manual/images/health.png)

### Join paths

*Database › Find a Join Path* (Ctrl+J): the shortest chain of relationships between two tables, in either
direction, and the `FROM … JOIN … ON …` SQL for it, quoted for the engine, with or without implied relationships.

![From shipment_items to regions in three joins](docs/manual/images/join-path.png)

### Compare two databases

*Database › Compare Databases* (Ctrl+Shift+C): pick two databases side by side — on the same server or different
ones, and any mix of SQL Server, PostgreSQL and SQLite — and AVAERD lists every structural difference between them.
It reads each catalogue (never any rows) and compares tables and views, columns (type, nullability, primary key),
unique keys, declared foreign keys, and — if you leave them ticked — indexes and descriptions. Row counts and
implied (guessed) relationships are left out, being volatile and heuristic.

Each difference is badged *A only*, *B only* or *changed* and grouped by table. Filter the list, narrow it to one
side, copy it as Markdown, or save the whole report as **plain text, Markdown, PDF or a Word document** (`.docx`).
Tables line up by name across schemas, so `dbo.Orders` compares against `public.orders`.

![Comparing two versions of the shop database](docs/manual/images/compare.png)

### Themes

*View › Theme*: System (follows this computer; dark where it doesn't say) or one of sixteen palettes, the same as
the other AVA apps: Dark, Nord, Dracula, Solarized, Monokai, Gruvbox, One Dark, Tokyo Night, Catppuccin, Sepia, Light
and high-contrast ones. The window and the diagram follow it; exports keep the white print look.

| Dark | Nord |
|---|---|
| ![Dark](docs/manual/images/theme-dark.png) | ![Nord](docs/manual/images/theme-nord.png) |
| **Solarized Light** | **High Contrast Dark** |
| ![Solarized Light](docs/manual/images/theme-solarized-light.png) | ![High Contrast Dark](docs/manual/images/theme-high-contrast-dark.png) |

### Saved diagrams, refresh, undo

`.erd` files keep your positions, hidden tables and options with a snapshot of the schema, so a diagram opens
without the database; the connection is saved **without its password**. *Database › Refresh Schema* (F5) reads the
database again, keeping your layout and placing new tables. Undo and redo (Ctrl+Z, Ctrl+Y) cover moving, arranging,
hiding and options.

### Export

SVG and PNG (exactly what's on screen, in the print look), a Mermaid `erDiagram` (GitHub, GitLab and many wikis
draw it; *File › Copy as Mermaid*), and a Markdown data dictionary. Descriptions go into both (a Description column
in the dictionary, attribute comments in Mermaid), and the dictionary lists each table's row count and indexes; an
SVG gives each line a title saying what it joins. Only the visible tables are exported.

```mermaid
erDiagram
    customers ||--o{ orders : "customer_id"
    employees |o--o{ orders : "employee_id"
    orders ||--o{ order_lines : "order_id"
    orders |o..o{ audit_log : "implied order_id"
```

### About

*Help › About AVAERD* draws a small claims database live, in the current theme, with declared keys solid and implied
ones dashed, above what AVAERD does, its version, and links to the source and the user guide.

![Help › About AVAERD](docs/manual/images/about.png)

## Getting it

Download the build for your platform from [Releases](https://github.com/Harlock123/AVAERD/releases): Windows,
macOS and Linux on Intel/AMD and ARM. Nothing to install; .NET is inside. Unzip or untar it, then:

- **Windows:** run `AVAERD.exe`.
- **macOS:** open `AVAERD.app` (drag it to Applications if you like). It isn't signed with an Apple developer ID,
  so the first time macOS won't open it: choose Done, then open **System Settings › Privacy & Security**, scroll
  down to the note about AVAERD and click **Open Anyway**. If macOS says instead that the app "is damaged", run
  `xattr -dr com.apple.quarantine AVAERD.app` in Terminal once, in the folder it is in.
- **Any system:** `AVAERD --version` (or `-v`) prints the version and opens no window.
- **Linux:** run `./AVAERD`. To put it in the app launcher (Omarchy's included) with its icon, run
  `./AVAERD install-desktop` once; again if you move it, and `./AVAERD uninstall-desktop` takes it out. It writes
  `~/.local/share/applications/avaerd.desktop` and the icon, and needs no root. The entry also offers AVAERD in
  the file manager's Open With for SQLite databases (`application/vnd.sqlite3`); it doesn't make it the default.

**The icon** (AVAERD's own): two tables joined by a crow's-foot relationship line, on a dark panel. It is drawn in
`AVAERD/Assets/Icon/AppIcon.svg` (and `AppIcon-small.svg`, simpler, for 16 to 24 px); `make-icons.sh` beside them
renders `AppIcon.ico` (the Windows .exe's `ApplicationIcon`, and every window's icon by `App.axaml`'s style),
`AppIcon.png` (the Linux desktop entry's) and `AppIcon.icns` (the macOS app bundle's). The macOS builds are made
on a Mac (`macos-15` in CI): the program goes in `AVAERD.app` with the icon and `packaging/macos/Info.plist`, and
`codesign` seals the whole bundle (ad hoc). CI also checks every download is one file with everything inside
(`tools/check_single_file.py`) and that every Windows `.exe` carries the icon (`tools/check_exe_icon.py`).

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

On macOS the program is inside the app: `AVAERD.app/Contents/MacOS/AVAERD`.

| Tool | What it does |
|---|---|
| `open_database` | Reads a database's structure from an engine and a connection string |
| `open_file` | Opens a SQLite file or a saved `.erd` from the working folder |
| `schema_overview` | Counts, the most-referred-to tables, tables without a primary key or any relationship, likely missing keys |
| `list_tables` | Tables and views, optionally filtered by table or column name |
| `describe_table` | Description, row count, columns (with descriptions), keys, unique keys, indexes, and relationships in and out |
| `list_relationships` | Every relationship, or one table's, with cardinality and whether it's declared |
| `find_join_path` | How two tables join, and the SQL |
| `check_health` | The schema health report (AV001…AV008), as Markdown |
| `compare_databases` | Every structural difference between two databases, as Markdown; optionally saved as `.md`, `.txt`, `.pdf` or `.docx` |
| `get_mermaid` | A Mermaid diagram of some or all tables, to show inline |
| `export_diagram` | Writes `.svg`, `.mmd`, `.md` or `.erd` for some or all tables |

![Help › AI Agents (MCP)](docs/manual/images/mcp-help.png)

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

`docs/manual/build.sh` takes the pictures (through the tests, on Avalonia's headless platform) and builds the user
guide's Word and PDF files from `docs/manual/build.js`; it needs Node with `docx` (`npm install` in `docs/manual`),
ImageMagick and LibreOffice. `--no-shots` reuses the pictures.

Every push to `main` builds and tests, then publishes self-contained single-file builds for win-x64, win-x86,
win-arm64, linux-x64, linux-arm64, linux-arm, osx-x64 and osx-arm64 to the rolling *latest* pre-release; a `v*`
tag makes a proper release.

## Project structure

```
AVAERD/
  Model/        Schema (tables, columns, keys, relationships), SchemaReader (the three catalogues),
                SqliteComments (descriptions from CREATE TABLE comments), Inference (implied relationships),
                HealthCheck (the AV001…AV008 checks), SchemaCompare (differences between two schemas),
                JoinPath, Db (connections)
  Diagram/      ErdDiagram (positions, hidden tables, options, .erd files), Metrics, AutoLayout,
                Scene (shapes, crow's feet) and Router (lines), LinkTip (what a line joins),
                ErdCanvas and SceneRenderer (Avalonia)
  Export/       SVG, Mermaid, Markdown, KeyScript (real keys from implied ones, and its linter),
                CompareReport (a comparison as text, Markdown, PDF and Word)
  Mcp/          The MCP server and its tools
  MainWindow, ConnectionStringDialog, ConnectionPanel (one connection, reused),
  Dialogs (message, question, join path), ImpliedDialogs (review implied relationships, the key script),
  HealthWindow (schema health), CompareDialog (pick two databases) and CompareWindow (the differences)
samples/        shop.sql and legacy.sql (no declared keys), and the .db files they build
docs/manual/    The user guide (.docx, .pdf), its builder and its pictures
tests/          xUnit v3: the sample schema, layout, routing, exports, files, MCP, the window, both servers
```

## License

MIT. © 2026 Lonnie Watson.
