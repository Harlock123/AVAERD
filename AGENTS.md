# AGENTS.md

Notes for anyone, human or AI agent, changing this code. `README.md` covers the features; this file covers how
the code is put together and the rules that keep it working.

## What this is

An entity-relationship diagram tool for SQL Server, PostgreSQL and SQLite, in C# on .NET 10 and Avalonia 11.3. It
reads a database's catalogue into a `Schema`, lays it out, and draws it in crow's-foot notation in the window,
as SVG and as PNG; it also writes Mermaid and Markdown, and serves MCP tools (`--mcp`) for AI agents.

## Commands

```bash
dotnet build AVAERD.sln
dotnet test AVAERD.sln                 # SQLite always; PostgreSQL and SQL Server with AVAERD_TEST_POSTGRES / _SQLSERVER
dotnet run --project AVAERD -- samples/shop.db
dotnet run --project AVAERD -- --mcp   # the MCP server on stdio (--root FOLDER)
docs/manual/build.sh                   # the README's and user guide's pictures, then the guide (.docx, .pdf)
sqlite3 samples/shop.db < samples/shop.sql                 # rebuild the sample (delete shop.db first)
```

## Layout

- `Model/Schema.cs`: `Schema`, `Table`, `Column`, `Relationship`. Tables are named `schema.name`
  (`main.` for SQLite). `Schema.Find`/`Get` accept the bare name when it's unambiguous. Cardinality is worked out
  from the keys, not stored: `IsOptional` (a child key column is nullable), `IsOneToOne` (the child's key columns
  are unique).
- `Model/SchemaReader.cs`: one reader per engine, a handful of catalogue queries each, then `Inference`. The only
  code that queries a catalogue. `Model/Db.cs`: connections, the only code that knows the ADO.NET providers.
- Descriptions, indexes and row counts: `Column.Description`, `Table.Description`, `Table.Indexes` (null when not
  read: views, and `.erd` files from before 0.3.0) and `Table.RowCount` (from statistics only; null when they don't
  say). SQLite has no comments catalogue, so `Model/SqliteComments.cs` reads `--` comments from the stored CREATE
  TABLE. `Model/HealthCheck.cs`: the AV001…AV008 checks (window: `HealthWindow.cs`; MCP: `check_health`). A check
  that needs indexes must skip tables whose `Indexes` is null.
- `Model/SchemaCompare.cs`: the structural difference between two `Schema`s — `Difference` (area, kind, where,
  message, the two values) and `Comparison`. Tables pair by full name, then by bare name when it's unambiguous
  (so `dbo.Orders` meets `public.orders`). It compares tables/views, columns, keys, declared foreign keys, and
  optionally indexes and descriptions; it never compares row counts or inferred relationships. `Export/CompareReport.cs`
  writes a `Comparison` as plain text, Markdown, PDF (QuestPDF) and Word (`DocumentFormat.OpenXml`). `CompareDialog.cs`
  picks two databases (two `ConnectionPanel`s, the dialog's reusable connection fields), `CompareWindow.cs` shows
  the differences beside the diagram, and the MCP tool `compare_databases` returns the Markdown report (and can save
  any of the four formats); `CompareTests` pins down the comparer and that every report format is written
  (the Word one validates as OpenXML).
- `Model/Inference.cs`: implied ("likely" in code and MCP) relationships, marked `Inferred`; `samples/legacy.db`
  and `SchemaTests.FindsImpliedRelationshipsInADatabaseThatDeclaresNone` pin down what it should find. `Model/JoinPath.cs`: breadth-first search over
  relationships in both directions, and the SQL.
- `Diagram/Diagram.cs`: `ErdDiagram` (schema + positions + hidden + options) and the `.erd` file format.
  `Metrics.cs`: every size; text is laid out by character count with a monospaced font so nothing needs measuring.
  `AutoLayout.cs`: layered layout per connected group, then packing. `Scene.cs`: `Scene.Build` turns a diagram into
  primitive shapes, and `Router` makes the lines; `Scene.Links` keeps each line's path for `Scene.LinkAt`, the
  hover hit test. `LinkTip.cs`: what a line joins, in words (the window's hover tip and the SVG's `<title>`). `ErdCanvas.cs`: `SceneRenderer` (Avalonia drawing, PNG) and
  the interactive `ErdCanvas`.
- `Export/Exporters.cs`: SVG (from the same `Scene`), Mermaid, Markdown. `Export/KeyScript.cs`: the kept implied
  relationships as ALTER TABLE statements, and `KeyScriptLinter`, the notes shown under the script.
- Reviewed implied relationships: `ErdDiagram.Review` takes turned-down ones out of `Schema.Relationships` into
  `ErdDiagram.Rejected` (saved in the `.erd`, kept out again by `Refresh`), so everything downstream simply doesn't
  see them. `ImpliedDialogs.cs` holds the review and script windows; `ImpliedReviewTests` pins both down.
- SyntaxColorizer (the script's editor) is 1.2.0 from `packages/` via `nuget.config` until that version is on
  nuget.org; its styles are included in `App.axaml`.
- `Mcp/ErdServer.cs`: the server (ModelContextProtocol.Core over stdio) and `ErdTools`, its tools.
- `MainWindow.axaml(.cs)`, `Dialogs.cs`, `ConnectionStringDialog` (copied from AVAQueryBuilder; fix both).
- `Theme.cs` (`Palette`, `AppTheme`) and `Look.cs` are copied from AVASyntheticPatients (fix both);
  `MainWindow.Theme.cs` is View › Theme. `Diagram/DiagramColours.cs`: the diagram's colours, `Print` for exports
  and `From(palette)` for the window. `Settings.cs`: preferences (theme, implied colour) in the user's settings
  folder; tests point `Settings.Folder` at a temporary one (`TestSetup.cs`).
- `tests/AVAERD.Tests`: `SchemaTests` (the sample, layout, routing, exports, files), `McpTests` (tools and the
  protocol), `RenderTests` (the window and PNG on Avalonia.Headless: one test, because the UI thread is the thread
  that set Avalonia up), `EngineTests` (real PostgreSQL and SQL Server, skipped without servers).

## Rules that keep it working

- **One picture, three outputs.** The window, SVG and PNG all draw `Scene.Build`. Change how something looks there,
  not in a renderer. Sizes come from `Metrics` only.
- **Never read rows.** Catalogue queries only (row counts come from statistics, never COUNT(*)); SQLite files open read-only (`Db.SqliteFile`). The MCP tools say so
  to agents; keep it true.
- **Never save passwords.** `.erd` files keep the connection through `Db.WithoutPassword`; Refresh asks again.
- **Keep old `.erd` files loading.** Add properties as optional; bump `Version` only for a change older builds
  can't read (they refuse newer versions).
- **Composite keys stay together**, their columns in the key's order (not the table's), in every reader.
- **Every engine reads the same schema the same way.** `EngineTests.Check` runs the same assertions on PostgreSQL
  and SQL Server; run it with servers (README) after touching a reader.
- **MCP tools**: a `[Description]` on the tool and every parameter (snake_case), a place in
  `McpTests.ServesTheProtocol`'s list, paths through `ErdTools.InsideRoot`.
- **The icon** is drawn in `Assets/Icon/AppIcon.svg` (and `AppIcon-small.svg` for 16 to 24 px); run
  `Assets/Icon/make-icons.sh` after changing either and commit the `.ico`, `.png` and `.icns` it writes. Every
  window gets the icon from a style in `App.axaml`, so new windows need nothing (add the new type to
  `RenderTests.EveryWindow_WearsTheIcon`'s list, which fails until you do). On macOS the build (on `macos-15`) puts the program in
  `AVAERD.app` (`packaging/macos/Info.plist`; CI fills in the csproj's version), seals it with `codesign` and
  starts the arm64 one with `--version`; CI fails if a Windows `.exe` lacks the icon (`tools/check_exe_icon.py`)
  or a download isn't one file (`tools/check_single_file.py`); on Linux,
  `AVAERD install-desktop` (`DesktopEntry.cs`, run by `Program` before any window) writes a desktop entry whose
  `StartupWMClass` is the window's X11 class, `AVAERD`.
- **`--version` / `-v`** prints `AVAERD <version>` (the csproj's `<Version>`, the one place it is set) and opens no
  window; on Windows it borrows the console it was started from (`AttachConsole`). Tagged releases start their
  notes with `packaging/release-install.md`.
- **Text in the window that may contain `_`** goes in a `TextBlock`, not as a string `Content`, which treats `_`
  as an access key.

## Making a change

- `dotnet test` with both servers up if you touched `SchemaReader`.
- Look at the pictures (`AVAERD_SHOTS`) if you touched layout, routing or drawing.
- Update `README.md` and the user guide (`docs/manual/build.js`) to match, and run `docs/manual/build.sh` for
  new pictures and a new .docx and .pdf. A new feature gets a picture in `ManualShots.cs`.
