// The AVAERD user guide, as a Word document: node build.js VERSION OUT.docx
// Pictures come from images/ (made by build.sh through the tests' ManualShots).
const fs = require("fs");
const path = require("path");
const {
  Document, Packer, Paragraph, TextRun, ImageRun, Table, TableRow, TableCell, WidthType, ShadingType, BorderStyle,
  HeadingLevel, AlignmentType, LevelFormat, Footer, Header, PageNumber, PageBreak, Bookmark, InternalHyperlink,
  TabStopType, TabStopPosition,
} = require("docx");

const version = process.argv[2] || "0.1.0";
const out = process.argv[3] || "AVAERD-User-Guide.docx";
const images = path.join(__dirname, "images");
const today = new Date().toLocaleDateString("en-US", { year: "numeric", month: "long", day: "numeric" });

const FONT = "Arial";
const MONO = "Courier New";
const ACCENT = "2F6DB5";
const INK = "1D2330";
const MUTED = "5F6778";
const TEXT_WIDTH = 9360; // 6.5 in of US Letter between 1 in margins

// ───────────── inline text: **bold**, `code`, *italic* ─────────────
function runs(text, base = {}) {
  const parts = [];
  const re = /(\*\*[^*]+\*\*|`[^`]+`|\*[^*]+\*)/g;
  let at = 0, m;
  while ((m = re.exec(text))) {
    if (m.index > at) parts.push(new TextRun({ text: text.slice(at, m.index), ...base }));
    const t = m[0];
    if (t.startsWith("**")) parts.push(new TextRun({ text: t.slice(2, -2), bold: true, ...base }));
    else if (t.startsWith("`")) parts.push(new TextRun({ text: t.slice(1, -1), font: MONO, size: 19, color: "7A3E00", ...base }));
    else parts.push(new TextRun({ text: t.slice(1, -1), italics: true, ...base }));
    at = m.index + t.length;
  }
  if (at < text.length) parts.push(new TextRun({ text: text.slice(at), ...base }));
  return parts;
}

const body = [];
const contents = [];
let chapter = 0;

const P = (text, opts = {}) => body.push(new Paragraph({ children: runs(text), spacing: { after: 120, line: 276 }, ...opts }));
const Note = (text) => body.push(new Paragraph({
  children: runs(text, { color: INK }), spacing: { before: 60, after: 160, line: 276 },
  shading: { type: ShadingType.CLEAR, fill: "EAF1FA", color: "auto" },
  border: { left: { style: BorderStyle.SINGLE, size: 18, color: ACCENT, space: 8 } }, indent: { left: 160, right: 160 },
}));
function H1(text) {
  chapter++;
  const id = `ch${chapter}`;
  contents.push({ id, text: `${chapter}. ${text}` });
  body.push(new Paragraph({ children: [new PageBreak()] }));
  body.push(new Paragraph({ heading: HeadingLevel.HEADING_1, children: [new Bookmark({ id, children: [new TextRun(`${chapter}. ${text}`)] })] }));
}
const H2 = (text) => body.push(new Paragraph({ heading: HeadingLevel.HEADING_2, children: [new TextRun(text)] }));
const H3 = (text) => body.push(new Paragraph({ heading: HeadingLevel.HEADING_3, children: [new TextRun(text)] }));
const Bullets = (items, level = 0) => items.forEach((t) => {
  if (Array.isArray(t)) return Bullets(t, level + 1);
  body.push(new Paragraph({ children: runs(t), numbering: { reference: "bullets", level }, spacing: { after: 60, line: 264 } }));
});
const Steps = (items) => {
  const ref = `steps${body.length}`;
  numberings.push({ reference: ref, levels: [{ level: 0, format: LevelFormat.DECIMAL, text: "%1.", alignment: AlignmentType.LEFT, style: { paragraph: { indent: { left: 540, hanging: 360 } } } }] });
  items.forEach((t) => body.push(new Paragraph({ children: runs(t), numbering: { reference: ref, level: 0 }, spacing: { after: 60, line: 264 } })));
};
const Code = (lines) => {
  lines.forEach((l, i) => body.push(new Paragraph({
    children: [new TextRun({ text: l === "" ? " " : l, font: MONO, size: 18, color: INK })],
    shading: { type: ShadingType.CLEAR, fill: "F1F3F6", color: "auto" },
    spacing: { before: i === 0 ? 80 : 0, after: i === lines.length - 1 ? 160 : 0, line: 240 }, indent: { left: 160, right: 160 },
    keepNext: i < lines.length - 1, keepLines: true,
  })));
};

let figure = 0;
function Img(file, caption, widthIn = 6.5) {
  const full = path.join(images, file);
  const data = fs.readFileSync(full);
  const w = data.readUInt32BE(16), h = data.readUInt32BE(20); // PNG IHDR
  const width = Math.round(widthIn * 96);
  const height = Math.round(width * h / w);
  figure++;
  body.push(new Paragraph({
    alignment: AlignmentType.CENTER, keepNext: true, spacing: { before: 120, after: 60 },
    children: [new ImageRun({ type: "png", data, transformation: { width, height }, altText: { title: caption, description: caption, name: file } })],
  }));
  body.push(new Paragraph({ alignment: AlignmentType.CENTER, spacing: { after: 200 }, children: [new TextRun({ text: `Figure ${figure}. `, bold: true, size: 18, color: MUTED }), ...runs(caption, { size: 18, color: MUTED })] }));
}

function TableOf(headers, rows, widths) {
  const total = widths.reduce((a, b) => a + b, 0);
  const border = { style: BorderStyle.SINGLE, size: 4, color: "C9CED6" };
  const borders = { top: border, bottom: border, left: border, right: border };
  const cell = (text, i, head) => new TableCell({
    borders, width: { size: widths[i], type: WidthType.DXA },
    shading: head ? { type: ShadingType.CLEAR, fill: "DCE7F5", color: "auto" } : undefined,
    margins: { top: 60, bottom: 60, left: 100, right: 100 },
    children: [new Paragraph({ children: runs(text, head ? { bold: true, size: 19 } : { size: 19 }), spacing: { after: 0, line: 252 } })],
  });
  body.push(new Table({
    width: { size: total, type: WidthType.DXA }, columnWidths: widths,
    rows: [new TableRow({ tableHeader: true, children: headers.map((h, i) => cell(h, i, true)) }), ...rows.map((r) => new TableRow({ cantSplit: true, children: r.map((c, i) => cell(c, i, false)) }))],
  }));
  body.push(new Paragraph({ spacing: { after: 120 }, children: [] }));
}

const numberings = [{
  reference: "bullets",
  levels: [0, 1, 2].map((level) => ({
    level, format: LevelFormat.BULLET, text: ["•", "–", "·"][level], alignment: AlignmentType.LEFT,
    style: { paragraph: { indent: { left: 540 + level * 360, hanging: 300 } } },
  })),
}];

// ═════════════════════════════ the guide ═════════════════════════════
// ═════════════════════════════ the guide ═════════════════════════════

H1("About this guide");
P("This guide describes every feature of **AVAERD**, a desktop application that draws entity-relationship diagrams of SQL Server, PostgreSQL and SQLite databases, finds the relationships a database implies but never declares, works out how any two tables join, and exports the diagram for documents, wikis and AI agents.");
P("It is written for the people who need to understand a database: developers joining a project, database administrators, data and reporting analysts, testers, architects writing documentation, and anyone handed a legacy system with no diagram. Chapters 2 to 13 follow the work from connecting to a database to exporting the result; chapters 14 to 18 are reference material.");
P("Every picture in this guide was taken from the application itself, running the same code you download, on the two sample databases that come with it: `shop.db`, a made-up shop, and `legacy.db`, a made-up membership system that declares no foreign keys at all.");
TableOf(["Convention", "Meaning"], [
  ["**Only Neighbours**", "A button, menu item or setting in the window."],
  ["View › Theme", "A menu, then the item in it."],
  ["Ctrl+I", "A keyboard shortcut (⌘ on a Mac where the system uses it)."],
  ["`customer_id`", "Something you type or see in the database: a table, a column, a command or a file."],
], [2600, 6760]);

H1("Introduction");
H2("What it does");
P("Point AVAERD at a database and, in a second or two, it reads the catalogue (tables, views, columns, primary and unique keys, and foreign keys, composite ones included) and draws the schema in crow's-foot notation, laid out so relationships read left to right: the tables that are referred to on the left, the tables that refer to them on their right.");
Img("window.png", "The main window with the sample shop database: the table list on the left, the diagram in the middle, the details of the chosen table on the right.");
P("From there you can explore it, choose how much of each table to show, find out how two tables join and get the SQL for it, switch on the relationships the database implies but doesn't declare, save the diagram with your layout, and export it as SVG, PNG, Mermaid or a Markdown data dictionary.");
H2("Who uses it, and for what");
TableOf(["Who", "What they use it for"], [
  ["Developers new to a system", "A picture of the schema on day one: which tables matter (the ones everything refers to), how they connect, and where the keys are."],
  ["Database administrators", "Checking a schema's keys: tables without a primary key, foreign keys that were never declared, one-to-one tables, self-references."],
  ["Report writers and analysts", "Find a Join Path: the chain of joins between two tables, as SQL ready to paste."],
  ["Architects and technical writers", "Diagrams for documents (SVG, PNG), for wikis and pull requests (Mermaid), and a data dictionary (Markdown)."],
  ["Teams with legacy databases", "Implied relationships: the links a database's column names make (`MEMBERID` to `MEMBER.ID`) when its designers left foreign keys out."],
  ["AI and automation work", "An MCP server, so Claude or another agent can read and explain a schema, find join paths and draw diagrams."],
], [2700, 6660]);
H2("Five ideas behind it");
Bullets([
  "**It reads structure, never rows.** AVAERD asks the database's catalogue about tables, columns and keys, and nothing else. SQLite files are opened read-only. It is safe to point at production.",
  "**Passwords are never saved.** A saved diagram keeps the connection without its password, and asks again when you refresh it.",
  "**Cardinality comes from the keys.** Whether a relationship is one-to-many or one-to-one, and whether a child may have no parent, is worked out from the keys and nullability the database already has, not typed in by hand.",
  "**What a database implies counts too.** Many databases leave foreign keys out on purpose; AVAERD can still draw the joins their column names make, in a colour of their own, so they are never mistaken for declared ones.",
  "**One picture, three outputs.** The window, the SVG and the PNG are drawn from the same shapes, so an export is exactly what you see.",
]);

H1("Getting started");
H2("Downloading and running");
P("Builds for Windows, macOS and Linux, on Intel/AMD and ARM, are on the project's releases page: **github.com/Harlock123/AVAERD/releases/latest**. Nothing else needs installing: the .NET runtime is included in the single executable.");
TableOf(["System", "Download", "To run"], [
  ["Windows (x64, x86, ARM64)", "`AVAERD-win-x64.zip` (or `-win-x86`, `-win-arm64`)", "Unzip and run `AVAERD.exe`."],
  ["macOS (Apple silicon, Intel)", "`AVAERD-osx-arm64.tar.gz` (or `-osx-x64`)", "Untar and open `AVAERD.app` (drag it to Applications if you like). The first time macOS won't open it (no Apple developer ID): click Open Anyway in System Settings › Privacy & Security. If it says the app is damaged, run `xattr -dr com.apple.quarantine AVAERD.app` in Terminal once."],
  ["Linux (x64, ARM64, ARM)", "`AVAERD-linux-x64.tar.gz` (or `-linux-arm64`, `-linux-arm`)", "Untar and run `./AVAERD`. Run `./AVAERD install-desktop` once to add it, with its icon, to the app launcher (`uninstall-desktop` takes it out)."],
], [2300, 3700, 3360]);
P("To build it yourself you need the .NET 10 SDK: `dotnet run --project AVAERD` from a copy of the source.");
H2("The window");
P("The window opens empty, with a hint about where to start.");
Img("start.png", "AVAERD when it starts: nothing open yet.");
P("It has five parts:");
Bullets([
  "**The menu bar**: File, Edit, View, Database and Help (chapter 15 lists every item).",
  "**The table list** on the left: a filter box, the **Show All**, **Hide All** and **Only Neighbours** buttons, and a checkbox for every table and view.",
  "**The diagram** in the middle, on a grid you can pan and zoom.",
  "**The details panel** on the right: the columns, keys and relationships of the table you click.",
  "**The status bar** along the bottom, which says what just happened, and the zoom on its right.",
]);
Note("You can drag the dividers either side of the diagram to make the table list or the details panel wider.");
H2("Trying it with the samples");
P("Two sample databases come with the source, in the `samples` folder:");
TableOf(["Sample", "What it shows"], [
  ["`shop.db`", "18 tables and a view: composite keys (`order_lines`), self-references (`employees.manager_id`, `categories.parent_id`), a one-to-one table (`customer_profiles`), a table with no primary key (`import_staging`), and an audit log whose keys were never declared."],
  ["`legacy.db`", "A membership system that declares no foreign keys at all, with key columns named every way legacy systems name them: `MEMBERID`, `MemberId`, `member_id`, `groupID`, lower-case `claimid`, a `tblGroupMain` table, and a table with no primary key."],
], [1800, 7560]);
P("Open one with **File › Open a SQLite File…**, or give it on the command line: `AVAERD samples/shop.db`.");

H1("Connecting to a database");
P("**File › Connect to a Database…** (Ctrl+Shift+O) opens the connection dialog. Choose the engine at the top; the fields below change to suit it, and the connection string at the bottom is built as you type. You can also edit the connection string by hand, for options the fields don't cover.");
H2("SQL Server");
Img("connect-sqlserver.png", "Connecting to SQL Server with SQL Server authentication.", 3.6);
Bullets([
  "**Server Name**: the server, `server\\instance` or `server,port`. **Browse…** looks for SQL Servers on your network and lists them.",
  "**Authentication**: **Windows Authentication** (your own login, on Windows) or **SQL Server Authentication** with a user name and password.",
  "**Database**: type one, or press **Refresh** to list the databases on the server and choose.",
  "**Test Connection** tries the connection and says whether it worked.",
]);
H2("PostgreSQL");
Img("connect-postgres.png", "Connecting to PostgreSQL.", 3.6);
P("Give the host (or `host:port`), the user name and password, and the database; **Refresh** lists the databases on the server.");
H2("SQLite");
Img("connect-sqlite.png", "Choosing a SQLite file.", 3.6);
P("Choose the database file with **Choose File…**. **File › Open a SQLite File…** does the same without the dialog. SQLite files are always opened read-only.");
H2("What AVAERD reads, and what it needs");
P("AVAERD reads the catalogue only: on SQL Server the `sys` views, on PostgreSQL `pg_catalog` and `information_schema`, on SQLite its `pragma` functions. It reads every schema the login can see. A login that can see the tables' definitions is enough; it never needs to read their rows, and it never changes anything.");
Note("Reading even a large database (thousands of tables) takes a few catalogue queries, not one per table, so it is quick over a slow network too.");
H2("Descriptions, indexes and row counts");
P("Besides the tables, columns and keys, AVAERD reads three things that help explain a database, all from the catalogue:");
TableOf(["", "SQL Server", "PostgreSQL", "SQLite"], [
  ["Descriptions of tables and columns", "The `MS_Description` extended property (what SSMS's table designer writes)", "`COMMENT ON TABLE` and `COMMENT ON COLUMN`", "`--` comments inside the `CREATE TABLE` (below)"],
  ["Indexes", "`sys.indexes`", "`pg_index`", "`pragma_index_list`"],
  ["About how many rows", "`sys.partitions`", "`pg_class.reltuples`, the planner's estimate", "`sqlite_stat1`, written by `ANALYZE`"],
], [2200, 2400, 2400, 2360]);
P("Row counts come from the statistics the database keeps for its query planner, never from counting rows, so they are approximate and cost nothing to read. A PostgreSQL table that has never been analysed, and a SQLite database that has never run `ANALYZE`, have no count, and none is shown.");
P("SQLite has no place for descriptions, but it keeps each table's `CREATE TABLE` exactly as it was written, comments included. A comment on the `CREATE TABLE` line describes the table; one at the end of a column's line describes that column; comment lines between columns describe the column that follows:");
Code([
  "CREATE TABLE orders ( -- One row per checkout; its lines are in order_lines.",
  "    order_id    INTEGER PRIMARY KEY,",
  "    employee_id INTEGER, -- Who took a phone order; empty for web orders.",
  "    -- new, paid, shipped, delivered or cancelled.",
  "    status      TEXT NOT NULL",
  ");",
]);

H1("Reading the diagram");
P("Each table is a box. Its header shows the table's name (with its schema when the database has more than one), coloured by schema, so tables in `sales` and `hr` are told apart at a glance. Views have a grey header and an italic name.");
Img("export-png.png", "The sample shop as a diagram (the PNG export, at the print look).");
P("When the database's statistics say how many rows a table has, the right of its header shows it, shortened: \"~392K rows\". **View › Show Row Counts** turns them off (a saved diagram remembers the choice).");
H2("Inside a box");
TableOf(["Mark", "Meaning"], [
  ["**PK**", "The column is in the primary key. Its name is bold."],
  ["**FK**", "The column is in a foreign key: it refers to another table."],
  ["**PF**", "Both: a primary key column that is also a foreign key (a one-to-one table, or part of a composite key)."],
  ["**UK**", "A unique key (not the primary key) that another table refers to."],
  ["**IK**", "In the implied colour: a column an implied relationship refers to that the database doesn't declare a key, such as `tblMemberMain.ID` in a database without primary keys. It shows only while implied relationships are shown."],
  ["*italic name*", "The column may be empty (NULL)."],
  ["Grey text on the right", "The column's type, as the database names it. View › Show Column Types hides them."],
], [2200, 7160]);
H2("The lines: crow's-foot notation");
P("A line joins a foreign key's row in the child table (the table that refers) to the row it refers to in the parent. Its ends say how many rows can be on each side:");
TableOf(["At the end", "Means"], [
  ["A crow's foot at the child", "Many: a parent can have many child rows."],
  ["A single bar at the child", "One-to-one: the child's key is unique, so a parent has at most one."],
  ["A circle beside the child's end", "A parent may have none."],
  ["Two bars at the parent", "Exactly one: every child row has a parent."],
  ["A circle and a bar at the parent", "Zero or one: the key may be empty, so a child row may have no parent."],
  ["A loop out to the right and back", "A self-reference: the table refers to itself (an employee's manager is an employee)."],
], [3200, 6160]);
P("Lines are square-cornered and routed through the gaps between tables; where the plain route would cross a box, the line goes round along the space between rows instead.");
P("**Help › Reading the Diagram** shows a summary of this chapter in the window.");
Img("legend.png", "Help › Reading the Diagram.", 3.4);
H2("What a line joins");
P("Rest the pointer on a line, declared or implied, and it lights up; a moment later a tip says what it joins:");
TableOf(["The tip shows", "For example"], [
  ["The two tables, child first", "MEMBER_ADDRESS → MEMBER"],
  ["Each child column and the parent column it refers to, one line per column of a composite key", "MEMBER_ADDRESS.MemberId → MEMBER.ID"],
  ["Whether the database declares it (with the key's name) or it is implied, in the implied colour", "Implied: not declared in the database, matched from column names"],
  ["Its cardinality, and whether the child's key may be empty", "Many-to-one: each MEMBER row can have many MEMBER_ADDRESS rows; MemberId is required"],
  ["For an implied relationship, a warning when the two columns' types differ", "Types differ: varchar(10) vs int"],
], [4200, 5160]);
Img("link-tip-canvas.png", "The pointer on the implied line from MEMBER_ADDRESS.MemberId to MEMBER.ID.", 5.6);
P("Where several lines share a gap, point at the part of the line nearest its child table, where it runs alone. An SVG export carries the same text as each line's title, so a web browser shows it when the pointer rests on the line.");

H1("Exploring a schema");
H2("Choosing a table");
P("Click a table in the diagram, or in the list on the left. Its box is outlined, the lines to and from it light up in orange, and the tables it joins are outlined too. The details panel shows its description and approximate row count, its columns (each with its description under it, when the database has one), its unique keys and indexes, the tables it refers to and the tables that refer to it.");
Img("selected-close-canvas.png", "orders chosen: its relationships lit up.");
Img("details.png", "The details panel for orders.", 2.6);
P("Each relationship in the details panel is a button: click one to go to that table. Click the diagram's background to choose nothing.");
P("Without choosing anything, rest the pointer on a column the database describes, or on the header of a table it describes, and after a moment a tip shows the description, with the column's type and whether it may be empty:");
Img("column-tip-canvas.png", "The pointer on orders.employee_id.", 4.6);
H2("Moving around");
TableOf(["To", "Do this"], [
  ["Move a table", "Drag it. Tables snap to a 10-unit grid, so lines stay straight when boxes are lined up."],
  ["Pan", "Drag the background."],
  ["Zoom", "The mouse wheel, about the pointer; or View › Zoom In (Ctrl+=) and Zoom Out (Ctrl+−)."],
  ["See everything", "View › Zoom to Fit (Ctrl+0)."],
  ["Actual size", "View › Actual Size (Ctrl+1)."],
  ["Lay it out again", "View › Arrange Automatically (Ctrl+L)."],
], [2600, 6760]);
H2("Finding, showing and hiding tables");
P("Type in the filter box at the top of the table list (Edit › Find a Table, Ctrl+F, puts the cursor there) to list only the tables that match. Case doesn't matter. Clicking a listed table chooses it and brings it into view.");
P("The filter limits the diagram as well as the list. While it has text, only the listed tables that are ticked are drawn, and the view zooms to fit them. **Arrange Automatically** lays out just those, exports include just those, and **Show All** and **Hide All** change just those. To diagram one corner of a big database, filter it, tick the tables you want and press Ctrl+L. Clearing the filter brings every ticked table back where it was. The filter isn't saved with the diagram, and **Only Neighbours** clears it, because a table's neighbours may not match it.");
TableOf(["Type", "To list"], [
  ["member", "Tables with \"member\" anywhere in their name, such as MEMBER, tblMemberMain and tblMemberAddress."],
  ["order*, tbl*main, member_??", "Tables whose whole name fits the pattern: * stands for any run of characters and ? for exactly one."],
  ["dbo.tbl*", "With a dot in it, the filter matches the name with its schema in front."],
  ["col:memberid, col:*_id", "Tables that have a column matching what follows col:, the same way."],
], [2600, 6760]);
Img("tables-filter.png", "The tables whose names start with \"order\": the diagram shows only these.", 2.2);
Img("filter-arranged-crop.png", "Filtered with col:customer_id, then Arrange Automatically (Ctrl+L): only the listed tables are laid out.");
P("Untick a table's checkbox to hide it from the diagram, and tick it to show it again. **Hide All** and **Show All** do every table at once (every listed table, while the filter has text). Hidden tables are left out of exports too, so this is also how you draw part of a schema.");
P("**Only Neighbours** keeps the chosen table and the tables it joins to, hides the rest, and lays them out again: the quickest way to look at one corner of a big schema.");
Img("neighbours.png", "Only Neighbours with orders chosen: seven tables of nineteen.");
H2("How much of each table to show");
P("The View menu has three levels of detail. Changing the level lays the diagram out again, since the boxes change size.");
TableOf(["Level", "Shows"], [
  ["All Columns", "Every column (the default)."],
  ["Keys Only", "Only the key columns (every marked column): the shape of a schema without the detail. Both ends of every line are listed, including a column an implied relationship points at."],
  ["Table Names Only", "Just the names: the most tables on one screen."],
], [2600, 6760]);
Img("keys-only.png", "Keys Only.");
Img("names-only.png", "Table Names Only.");
P("**View › Show Column Types** turns the types on the right of each row on and off.");
H2("The layout");
P("**Arrange Automatically** places the tables of each connected group in columns: parents (lookup and referenced tables) on the left, their children to the right, ordered to keep lines short. Groups are packed together, and tables with no relationships go in a grid at the end.");
P("When a column would be taller than a wide screen (forty tables that all refer to one member table, say), it wraps into several columns side by side, so the diagram spreads across rather than down.");
Img("wide.png", "A membership schema of 54 tables: forty detail tables that refer to tblMemberMain wrap into columns.");
H2("Undo and redo");
P("**Edit › Undo** (Ctrl+Z) and **Redo** (Ctrl+Y) cover moving and arranging tables, showing and hiding them, the level of detail and the View options.");

H1("Implied relationships");
H2("Why they matter");
P("Many databases leave foreign keys out on purpose, so rows can be loaded in any order without the database refusing a child before its parent arrives. Their designers still named the columns so people could tell how tables join: `CLAIM.MEMBERID` holds a `MEMBER.ID`. Without declared keys, a diagram tool shows only a scatter of boxes.");
P("AVAERD finds those joins from the columns' names and types, and calls them **implied relationships**. They start hidden, so what you see first is what the database itself declares; the status bar says how many it found.");
Img("implied-off.png", "legacy.db as it opens: no declared keys, so no lines; the status bar counts eight implied relationships.");
H2("Showing them");
P("**View › Show Implied Relationships (not declared)** (Ctrl+I) switches them on and off. They are drawn as dashed lines in a colour of their own, and their columns' FK marks take the same colour. They keep their colour when their table is chosen, so they are never mistaken for declared keys. In the details panel they are marked \"(implied, not declared)\".");
Img("implied-close-canvas.png", "Implied relationships shown, with MEMBER chosen.");
Img("implied-details.png", "MEMBER's details: every relationship is implied.", 2.6);
P("In **Keys Only**, both ends of every implied relationship stay in their boxes. A column an implied relationship points at that the database doesn't declare a key is marked **IK** (implied key) in the implied colour, in the diagram and in the details panel.");
Img("implied-keys-only-crop.png", "Keys Only on legacy.db: PROVIDER declares no key, so ProviderID is marked IK.");
H2("Reviewing them");
P("Once they are shown you have a choice. Take what AVAERD found and carry on, or check each one with **View › Review Implied Relationships…** (Ctrl+Shift+I), which is there only while implied relationships are shown.");
P("The review lists every implied relationship with its columns' types and whether it points at a declared key. Each is ticked to start with. Untick the ones that are wrong and click **Keep Ticked**. The filter box narrows a long list, and **Tick All** and **Untick All** act on the relationships listed.");
Img("review-implied.png", "Reviewing: NOTE.member_id is unticked, so it will be turned down.", 5.2);
P("A turned-down relationship is left out everywhere: the diagram, the details panel, Keys Only, Only Neighbours, exports, join paths and the key script. The review still lists it, unticked, so you can tick it again later. The choice is saved with the diagram and survives **Refresh Schema**, which finds the relationship again and leaves it out again. Ctrl+Z undoes a review.");
H2("Choosing their colour");
P("**View › Implied Relationship Colour** offers green (the default), purple, magenta, blue and red, all distinct from declared lines and from the orange of a chosen table. The choice is remembered between runs.");
Img("implied-purple.png", "Implied relationships in purple.");
H2("How AVAERD finds them");
P("A column implies a relationship to another table when all of these hold:");
Bullets([
  "It isn't already in a declared foreign key, and it isn't its own table's key.",
  "Its type fits the other table's key: both whole numbers (`int`, `bigint`, `INTEGER`, `numeric(10,0)`), both text, or both GUIDs.",
  "Its name is the other table's key name (`orders.customer_id` and `customers.customer_id`), or the other table's name with a key ending.",
  "Only one table fits. When two fit equally well, AVAERD leaves the column alone rather than guess.",
]);
TableOf(["Key endings", "Examples"], [
  ["`ID`, `Id`, `_id`", "`MEMBERID`, `MemberId`, `member_id`, `CustomerID`"],
  ["`_fk`, `FK`, `_key`", "`order_fk`, `OrderFK`, `product_key`"],
  ["`No`, `_no`, `Num`, `_num`, `_code`", "`MemberNo`, `member_no`, `state_code`"],
], [3000, 6360]);
P("Table names are matched generously:");
Bullets([
  "**Plurals**: `member_id` finds `MEMBERS` as well as `MEMBER`.",
  "**Prefixes**: `tbl` and `tb` are ignored, so `MemberID` finds `tblMember`.",
  "**Qualifiers**: a trailing Main, Master, Info, Detail, Data, Base, Core, Header, Record, List or Primary is ignored, so `memberID` finds `tblMemberMain.ID`. An exact name wins over a qualified one, and a table such as `tblMemberAddress` is not taken for the member table, because Address is not a qualifier.",
  "**Tables without a primary key**: the key is taken to be a one-column unique key, or else a column called `ID` or named after the table (`PROVIDER.ProviderID`).",
]);
P("Names that only might be keys (all lower-case `memberid`, or `MEMBERNO`) count only when a table has exactly that name, so columns such as `paid` and `valid` are never taken for keys.");
H2("Scripting real keys from them");
P("Implied relationships you keep can become real foreign keys. **Database › Script Real Keys from Implied…** writes the ALTER TABLE statements that declare them, for the database you are connected to. The command is there while implied relationships are shown and at least one is kept.");
Img("script-keys.png", "The key script for SQL Server, with its notes under it.", 6.2);
P("The script is coloured by SyntaxColorizer. Under it, **Notes** lists what needs reading before you run it: warnings first, then notes, each with its line. Click a note to go to its line. You can edit the script in the window before you save it.");
TableOf(["Note", "What it means"], [
  ["isn't declared a key, so it gets a unique key to point at", "A foreign key must point at a primary or unique key. AVAERD also accepts a column called ID or named after its table, so the script adds a unique key first. That fails if the column holds the same value twice."],
  ["is int but … is bigint", "The two columns' types differ. SQL Server needs them to match exactly; change one or leave that key out."],
  ["Existing rows aren't checked", "The default. Each key is added WITH NOCHECK (SQL Server) or NOT VALID (PostgreSQL): rows already there that break it stay, but new and changed rows are checked. Check the data, then trust the key (WITH CHECK CHECK CONSTRAINT, or VALIDATE CONSTRAINT)."],
  ["Checks every existing row", "With **Check existing rows** ticked. The statement fails if any row refers to a parent that isn't there."],
], [3400, 5960]);
P("**Wrap in a transaction** (on by default) puts the script in one transaction, so all the keys go in or none do. **Copy** puts the script on the clipboard, and **Save…** writes it to a `.sql` file.");
P("SQLite can't add a foreign key to a table that already exists, so for SQLite the script lists, table by table, the FOREIGN KEY clause to make each table again with, and how to do it.");
Note("AVAERD never runs the script: it reads catalogues only. Run it yourself, on a copy first, after checking the data.");
H2("Where else they appear");
Bullets([
  "**Find a Join Path** can use them (chapter 8).",
  "**Keys Only** keeps their columns, and **Only Neighbours** follows them, while they are shown.",
  "Exports draw them as dashed lines (SVG, PNG and Mermaid) and mark them \"(implied)\" (Markdown).",
  "A saved diagram remembers whether they were shown, and which were turned down.",
]);
Note("Implied relationships are a good guess, not a fact. Before relying on one, check the data: for example, that every `CLAIM.MEMBERID` has a matching `MEMBER.ID`. Turn down the wrong ones in the review.");

H1("Finding a join path");
P("**Database › Find a Join Path…** (Ctrl+J) answers \"how do I get from this table to that one?\". Choose the two tables (the chosen table is filled in for you); AVAERD finds the shortest chain of relationships between them, in either direction, and writes the joins as SQL.");
Img("join-path.png", "From shipment_items to regions: three joins.", 4.6);
Bullets([
  "The first line names the tables the path goes through.",
  "The SQL uses short aliases (`t0`, `t1`…) and quotes names the engine's way: `[brackets]` on SQL Server, `\"double quotes\"` on PostgreSQL and SQLite.",
  "A join that uses an implied relationship is marked with a comment. Untick **Use implied relationships (not declared) too** to use declared keys only.",
  "**Copy SQL** puts it on the clipboard, to paste into a query and add the columns you want.",
]);

H1("Checking schema health");
P("**Database › Check Schema Health…** (Ctrl+Shift+H) looks through the schema for the things that make databases slow, inconsistent or hard to follow, and lists them, warnings first. It reads only what AVAERD has already read from the catalogue, so it is instant and touches nothing.");
Img("health.png", "The health check on the sample shop, with an unindexed foreign key chosen.", 5.6);
H2("What it checks");
TableOf(["Code", "Finds", "Why it matters, and what to do"], [
  ["AV001 warning", "A table with no primary key", "Rows can't be told apart reliably, and replication, many tools and ORMs need a key. Declare one; when a unique key already exists, AVAERD names it."],
  ["AV002 warning", "A foreign key with no index", "Joining from the parent, and deleting or changing a parent row, must scan the whole child table. Add an index that starts with the key's columns. An index whose first columns are the key's, in any order, counts; a partial (filtered) index doesn't."],
  ["AV003 warning", "A key whose type differs from the column it refers to", "Every join converts one side, which can stop an index being used, and some values may not fit. Make the types the same."],
  ["AV004 warning", "An implied relationship to a column that isn't unique", "It can't become a real foreign key until the column is declared unique (Script Real Keys from Implied adds that)."],
  ["AV005 note", "Two indexes on the same columns", "One is enough; each slows every insert, update and delete. Drop one."],
  ["AV006 note", "A foreign key that may be empty", "A child row needn't have a parent. Often intended (an order taken on the web has no salesperson); if not, make the column NOT NULL."],
  ["AV007 note", "A table with no relationships", "Nothing refers to it and it refers to nothing: a lookup kept somewhere else, a log, a staging table, or left over."],
  ["AV008 note", "One column name spelt several ways", "`MemberId`, `member_id` and `MEMBERID` are usually one idea written by different hands. One spelling makes the schema easier to search and join."],
], [1500, 2600, 5260]);
P("Implied relationships are checked like declared ones while they are shown (Ctrl+I), so an implied key with no index is listed too; hide them to check declared keys only.");
H2("Using the report");
Bullets([
  "Click a finding to show its table: it is chosen and scrolled into view, unhidden (and the filter cleared) if need be. The window stays open beside the diagram while you look.",
  "Show **Warnings only** or **Notes only**, or type in the filter box to list only findings whose table, column, code or text contains it.",
  "**Copy** puts the report on the clipboard as Markdown, and **Save…** writes it to a `.md` file, grouped by check, for a ticket or a review.",
]);
Note("A diagram saved by AVAERD 0.2 or earlier doesn't hold indexes, so AV002 and AV005 can't be checked and the report says so. Database › Refresh Schema (F5) reads them.");

H1("Comparing two databases");
P("**Database › Compare Databases…** (Ctrl+Shift+C) answers \"what is different between these two?\". It is made for the everyday questions of keeping databases in step: does test match production, did a migration run everywhere, what changed between two releases. Pick two databases side by side — database A on the left, database B on the right — each any engine, server or file, and compare them. They can be on the same server or different ones, and even different engines (SQL Server against PostgreSQL, say).");
Img("compare.png", "Comparing two versions of the shop database: the differences grouped by table, each badged with the side it is on.", 5.8);
P("AVAERD reads each database's catalogue — never any rows, the same as everywhere else — and lists every structural difference. A difference is badged **A only** (in the left database but not the right), **B only** (in the right but not the left) or **changed** (in both, but not the same), and the list is grouped by table.");
H2("What it compares");
TableOf(["Element", "What counts as a difference"], [
  ["Tables and views", "A table or view in one database and not the other; a name that is a table on one side and a view on the other."],
  ["Columns", "A column in one and not the other, or one whose data type, nullability or primary-key membership differs."],
  ["Keys", "A primary key or unique key on one side and not the other (its columns, in any order)."],
  ["Foreign keys", "A declared foreign key — child table and columns to parent table and columns — on one side and not the other. Implied (guessed) relationships are never compared."],
  ["Indexes", "An index present on one side only, or one whose columns or uniqueness differ. Tick off **Compare indexes** to skip them when index names differ by environment."],
  ["Descriptions", "A table or column comment that differs, or is on one side only. Tick off **Compare descriptions** to ignore them."],
], [1700, 6660]);
P("Tables line up by their full `schema.name` first, then by bare name when it is unambiguous, so `dbo.Orders` on SQL Server compares against `public.orders` on PostgreSQL. Row counts are never compared: they come from statistics and change on their own.");
H2("Reading and saving the result");
Bullets([
  "The counts at the top say how many differences there are and how they split between the two sides.",
  "Narrow the list to **Only in A**, **Only in B** or **Changed**, or type in the filter box to list only differences whose table, column or text contains it. For a changed column, the two values are shown underneath (A on the left, B on the right).",
  "**Copy** puts the report on the clipboard as Markdown. **Save…** writes the whole report as **plain text, Markdown, a PDF, or a Word document** (`.docx`) — ready for a migration ticket, a release note or a review.",
]);
Note("Comparing reads both databases afresh each time, so it always reflects what is there now, not a saved diagram.");

H1("Saving diagrams");
P("**File › Save Diagram** (Ctrl+S) and **Save Diagram As…** (Ctrl+Shift+S) write an `.erd` file: the table positions you chose, the hidden tables, the View options, and a copy of the schema. **File › Open Diagram…** (Ctrl+O) opens one, without needing the database.");
Bullets([
  "The connection is saved too, so the diagram knows where it came from, but **never its password**.",
  "**Database › Refresh Schema** (F5) reads the database again (asking for the password if it needs one), keeps your layout, places new tables beside it, and says how many tables are new and how many have gone.",
  "The title bar shows a `•` while there are unsaved changes, and AVAERD asks before closing or opening something else over them.",
  "`.erd` files are JSON, so they sit well in source control next to the code that uses the database.",
]);

H1("Exporting");
P("**File › Export** writes the diagram in four forms. Only the tables currently shown are exported, so hide tables first (or use Only Neighbours) to export part of a schema.");
TableOf(["Export", "What you get", "Good for"], [
  ["SVG Image…", "A vector drawing, exactly as on screen, in the white print look; each line's title says what it joins.", "Documents and web pages; scales to any size."],
  ["PNG Image…", "A picture at twice the screen's resolution, in the print look.", "Slides, e-mail, tickets."],
  ["Mermaid Diagram…", "A Mermaid `erDiagram` text file (`.mmd`).", "GitHub, GitLab, Azure DevOps and many wikis draw it from the text."],
  ["Markdown Data Dictionary…", "A `.md` file: every table's columns, types, nullability, keys and references.", "Documentation that lives with the code."],
], [2300, 3900, 3160]);
P("**File › Copy as Mermaid** puts the Mermaid text on the clipboard, to paste straight into a pull request or a wiki page.");
H2("Mermaid");
Code([
  "erDiagram",
  "    orders {",
  "        INTEGER order_id PK \"not null\"",
  "        INTEGER customer_id FK \"not null\"",
  "        INTEGER employee_id FK",
  "        TEXT status \"not null\"",
  "    }",
  "    customers ||--o{ orders : \"customer_id\"",
  "    employees |o--o{ orders : \"employee_id\"",
  "    orders |o..o{ audit_log : \"implied order_id\"",
]);
P("Declared relationships are solid (`--`) and implied ones dotted (`..`); the ends follow the same crow's-foot rules as the window.");
H2("Markdown data dictionary");
Code([
  "## main.orders",
  "",
  "One row per checkout; its lines are in order_lines.",
  "",
  "About 391,520 rows.",
  "",
  "| Column | Type | Null | Key | References | Description |",
  "|---|---|---|---|---|---|",
  "| order_id | INTEGER | no | PK |  |  |",
  "| customer_id | INTEGER | no | FK | main.customers.customer_id |  |",
  "| employee_id | INTEGER | yes | FK | main.employees.employee_id | Who took a phone order; empty for web orders. |",
  "",
  "Indexes: PRIMARY KEY (order_id) primary key; ix_orders_customer (customer_id).",
  "",
  "Referred to by: main.order_lines (order_id); main.payments (order_id); …",
]);
P("The dictionary gives each table's description, row count and indexes, and adds a Description column when any of its columns has one. In Mermaid, a column's description becomes its attribute comment.");
Note("Exports always use the white print look, whatever theme the window is in, so diagrams look the same in every document.");

H1("Themes");
P("**View › Theme** chooses how the window and the diagram look. AVAERD has the same themes, and the same default, as the other AVA applications:");
Bullets([
  "**System (follows this computer)**, the default: light or dark as your computer is set, and it changes when your computer does. On Linux it asks the desktop's settings portal, then GNOME's setting; where neither says, it is dark.",
  "**Dark palettes**: Dark, Nord, Dracula, Solarized Dark, Monokai, Gruvbox Dark, One Dark, Tokyo Night, Catppuccin Mocha and High Contrast Dark.",
  "**Light palettes**: Light, Solarized Light, Gruvbox Light, Catppuccin Latte, Sepia and High Contrast Light.",
]);
P("The choice is remembered. Every palette is checked for readable contrast: text, types, key marks and lines.");
Img("theme-dark.png", "Dark.");
Img("theme-nord.png", "Nord.");
Img("theme-dracula.png", "Dracula.");
Img("theme-solarized-light.png", "Solarized Light.");
Img("theme-high-contrast-dark.png", "High Contrast Dark.");

H1("AI agents (MCP)");
P("AVAERD is also a Model Context Protocol (MCP) server, so Claude Code, Claude Desktop or another AI agent can open a database, read and explain its schema, find join paths, and draw diagrams. Run as a server, it has no window:");
Code(["AVAERD --mcp [--root FOLDER]"]);
P("`--root` is the working folder: the agent's file paths start there and can't leave it (the current folder if not given). **Help › AI Agents (MCP)** shows the commands.");
Img("mcp-help.png", "Help › AI Agents (MCP).", 3.4);
H2("Adding it to an agent");
P("Claude Code:");
Code(["claude mcp add avaerd -- /path/to/AVAERD --mcp --root /path/to/project"]);
P("Claude Desktop and other agents that use a JSON configuration:");
Code([
  "{",
  "  \"mcpServers\": {",
  "    \"avaerd\": {",
  "      \"command\": \"/path/to/AVAERD\",",
  "      \"args\": [\"--mcp\", \"--root\", \"/path/to/project\"]",
  "    }",
  "  }",
  "}",
]);
H2("The tools");
TableOf(["Tool", "What it does"], [
  ["`open_database`", "Reads a database's structure, given an engine (`sqlserver`, `postgresql` or `sqlite`) and a connection string."],
  ["`open_file`", "Opens a SQLite file or a saved `.erd` diagram from the working folder."],
  ["`schema_overview`", "Counts, the most-referred-to tables, tables without a primary key or any relationship, and the implied relationships."],
  ["`list_tables`", "Tables and views, optionally only those whose table or column names contain some text."],
  ["`describe_table`", "A table's description and approximate row count, its columns (with descriptions), keys, unique keys, indexes, and its relationships in and out."],
  ["`list_relationships`", "Every relationship (or one table's), with its cardinality and whether it is declared."],
  ["`find_join_path`", "How two tables join, and the SQL."],
  ["`check_health`", "The schema health report (chapter 9), as Markdown."],
  ["`compare_databases`", "Every structural difference between two databases (chapter 10), as Markdown; it can also save the report as `.md`, `.txt`, `.pdf` or `.docx` in the working folder. It doesn't change what is open."],
  ["`get_mermaid`", "A Mermaid diagram of some or all of the tables, to show inline."],
  ["`export_diagram`", "Writes `.svg`, `.mmd`, `.md` or `.erd` for some or all of the tables into the working folder."],
], [2300, 7060]);
P("The server keeps to the same rules as the window: it reads structure only, never rows, and never saves a password. In the tools, implied relationships are called \"likely\".");
H2("Things to ask");
Bullets([
  "\"Open samples/legacy.db and tell me which tables are the heart of this schema.\"",
  "\"Which tables have no primary key, and which foreign keys look missing?\"",
  "\"How do I join shipment_items to regions? Give me the SQL.\"",
  "\"Check the schema's health and write the CREATE INDEX statements for the unindexed foreign keys.\"",
  "\"Draw the orders table and its neighbours as a Mermaid diagram.\"",
  "\"Write a data dictionary of the whole database to docs/schema.md.\"",
]);

H1("Menus and keyboard shortcuts");
TableOf(["Menu", "Item", "Shortcut", "What it does"], [
  ["File", "Connect to a Database…", "Ctrl+Shift+O", "SQL Server, PostgreSQL or SQLite (chapter 4)."],
  ["File", "Open a SQLite File…", "", "Open a SQLite database directly, read-only."],
  ["File", "Open Diagram…", "Ctrl+O", "Open a saved `.erd` diagram."],
  ["File", "Save Diagram / Save Diagram As…", "Ctrl+S / Ctrl+Shift+S", "Save the diagram (chapter 11)."],
  ["File", "Export › SVG, PNG, Mermaid, Markdown", "", "Export the shown tables (chapter 12)."],
  ["File", "Copy as Mermaid", "", "Mermaid text to the clipboard."],
  ["File", "Exit", "", "Close the application."],
  ["Edit", "Undo / Redo", "Ctrl+Z / Ctrl+Y", "Undo or redo a change to the layout or options."],
  ["Edit", "Find a Table", "Ctrl+F", "Go to the filter box."],
  ["View", "Arrange Automatically", "Ctrl+L", "Lay the diagram out again."],
  ["View", "Zoom to Fit / In / Out / Actual Size", "Ctrl+0 / Ctrl+= / Ctrl+− / Ctrl+1", "Zoom."],
  ["View", "All Columns / Keys Only / Table Names Only", "", "The level of detail."],
  ["View", "Show Column Types", "", "Types on or off."],
  ["View", "Show Row Counts", "", "Approximate row counts in the headers on or off."],
  ["View", "Show Implied Relationships", "Ctrl+I", "Implied relationships on or off (chapter 7)."],
  ["View", "Review Implied Relationships…", "Ctrl+Shift+I", "Keep or turn down each implied relationship (chapter 7)."],
  ["View", "Implied Relationship Colour", "", "Green, purple, magenta, blue or red."],
  ["View", "Theme", "", "System or one of sixteen palettes (chapter 13)."],
  ["Database", "Refresh Schema", "F5", "Read the database again, keeping the layout."],
  ["Database", "Find a Join Path…", "Ctrl+J", "Joins between two tables, as SQL (chapter 8)."],
  ["Database", "Check Schema Health…", "Ctrl+Shift+H", "Missing keys and indexes, mismatched types and more (chapter 9)."],
  ["Database", "Compare Databases…", "Ctrl+Shift+C", "Every structural difference between two databases (chapter 10)."],
  ["Database", "Script Real Keys from Implied…", "", "The kept implied relationships as foreign keys, to save as .sql (chapter 7)."],
  ["Help", "Reading the Diagram", "", "What the boxes, marks and lines mean."],
  ["Help", "AI Agents (MCP)", "", "How to connect an AI agent."],
  ["Help", "About AVAERD", "", "A live picture of what AVAERD draws, the version, links to the source and this guide, and the licence."],
], [1000, 2900, 2200, 3260]);
H2("With the mouse");
TableOf(["Action", "Result"], [
  ["Click a table", "Choose it: outline it, light up its relationships, show its details."],
  ["Drag a table", "Move it (snaps to a 10-unit grid)."],
  ["Drag the background", "Pan."],
  ["Mouse wheel", "Zoom about the pointer."],
  ["Rest the pointer on a line", "Light it up and show a tip: the tables and columns it joins, declared or implied, and its cardinality."],
  ["Rest the pointer on a described table or column", "Show its description in a tip."],
  ["Click a relationship in the details panel", "Go to the table at its other end."],
], [3000, 6360]);
Img("about.png", "Help › About AVAERD: the diagram at the top is drawn live, in the current theme.", 5.2);

H1("The command line");
TableOf(["Command", "What it does"], [
  ["`AVAERD`", "Start with nothing open."],
  ["`AVAERD FILE`", "Open a saved diagram (`.erd`) or a SQLite database straight away."],
  ["`AVAERD --mcp [--root FOLDER]`", "Run as an MCP server on standard input and output, with no window (chapter 14)."],
  ["`AVAERD --mcp --help`", "Show the server's options."],
  ["`AVAERD install-desktop`", "Linux: add AVAERD, with its icon, to the app launcher (writes `~/.local/share/applications/avaerd.desktop`). Run it again after moving the program."],
  ["`AVAERD uninstall-desktop`", "Linux: take it out of the app launcher again."],
], [3400, 5960]);
P("On macOS the program is inside the app: `AVAERD.app/Contents/MacOS/AVAERD`, which is the path to give for these commands and to an agent.");
P("Settings (the theme and the implied relationships' colour) are kept in `settings.json` in the AVAERD folder of your user settings: `%APPDATA%\\AVAERD` on Windows, `~/.config/AVAERD` on Linux, `~/Library/Application Support/AVAERD` on macOS.");

H1("Questions and answers");
H3("The diagram has no lines.");
P("The database declares no foreign keys. Press Ctrl+I to show the relationships its column names imply (chapter 7).");
H3("A relationship I expected isn't implied.");
P("Check that the column's type fits the key's (a text `MEMBERID` won't match a whole-number `MEMBER.ID`), that only one table fits its name, and that the name has a key ending. If two tables fit equally well, AVAERD leaves it out rather than guess.");
H3("An implied relationship is wrong.");
P("Turn it down: View › Review Implied Relationships (Ctrl+Shift+I), untick it, and click Keep Ticked. It is left out of the diagram, exports, join paths and the key script, and the diagram remembers.");
H3("A table shows no row count.");
P("Row counts come from the database's statistics, never from counting. Run `ANALYZE` (SQLite, PostgreSQL) and refresh (F5). Views never have one.");
H3("The health check lists a foreign key I've indexed.");
P("The index must start with the key's columns: an index on (`created_at`, `customer_id`) doesn't help find rows by `customer_id`. Partial (filtered) indexes don't count, since they cover only some rows.");
H3("Refresh asks for a password.");
P("Passwords are never saved with a diagram, so refreshing a diagram that was opened from a file asks for it again.");
H3("Can it change my database?");
P("No. It runs catalogue queries only, never reads rows, and opens SQLite files read-only. Script Real Keys from Implied writes a script for you to run; AVAERD doesn't run it.");
H3("Lines cross a table.");
P("Press Ctrl+L to lay the diagram out again, or drag the table aside; lines are routed round the tables where they are.");
H3("The theme doesn't follow my Linux desktop.");
P("System reads the desktop's settings portal (`org.freedesktop.appearance color-scheme`), then GNOME's setting. Where neither says, it is dark. Choose Light or Dark in View › Theme to set it yourself.");
H3("Why does the export look different from my dark window?");
P("Exports always use the white print look, so they read well in documents. The layout, lines and selection are the same.");

H1("Licence and acknowledgements");
P("AVAERD is open source under the MIT licence, by Lonnie Watson. The source is at **github.com/Harlock123/AVAERD**.");
Bullets([
  "Built with .NET 10 and Avalonia, with Microsoft.Data.SqlClient, Npgsql and Microsoft.Data.Sqlite for the databases, and the Model Context Protocol C# SDK for the MCP server, and SyntaxColorizer (on AvaloniaEdit) for the key script.",
  "Theme palettes are after Nord, Dracula, Solarized, Monokai, Gruvbox, One Dark, Tokyo Night and Catppuccin, whose authors publish them for anyone to use.",
  "Crow's-foot notation is Gordon Everest's.",
]);

// ───────────── the title page and contents ─────────────
const cover = fs.readFileSync(path.join(images, "export-png.png"));
const coverW = 576, coverH = Math.round(coverW * cover.readUInt32BE(20) / cover.readUInt32BE(16));
const titlePage = [
  new Paragraph({ spacing: { before: 2000 }, children: [new TextRun({ text: "AVAERD", font: FONT, size: 72, bold: true, color: INK })] }),
  new Paragraph({ spacing: { after: 240 }, border: { bottom: { style: BorderStyle.SINGLE, size: 12, color: ACCENT, space: 8 } }, children: [new TextRun({ text: "User Guide", font: FONT, size: 40, color: ACCENT })] }),
  new Paragraph({ spacing: { after: 120 }, children: [new TextRun({ text: "Live entity-relationship diagrams of SQL Server, PostgreSQL and SQLite databases, the relationships they imply, and how their tables join.", size: 26, color: MUTED, italics: true })] }),
  new Paragraph({ spacing: { before: 600 }, alignment: AlignmentType.CENTER, children: [new ImageRun({ type: "png", data: cover, transformation: { width: coverW, height: coverH }, altText: { title: "The sample shop database as a diagram", description: "Nineteen tables in crow's-foot notation", name: "cover" } })] }),
  new Paragraph({ spacing: { before: 1000 }, children: [new TextRun({ text: `Version ${version}`, size: 24, bold: true, color: INK })] }),
  new Paragraph({ children: [new TextRun({ text: today, size: 22, color: MUTED })] }),
  new Paragraph({ spacing: { before: 120 }, children: [new TextRun({ text: "github.com/Harlock123/AVAERD", size: 22, color: ACCENT })] }),
  new Paragraph({ children: [new PageBreak()] }),
  new Paragraph({ heading: HeadingLevel.HEADING_1, children: [new TextRun("Contents")] }),
  ...contents.map((c) => new Paragraph({
    spacing: { after: 80 },
    children: [new InternalHyperlink({ anchor: c.id, children: [new TextRun({ text: c.text, color: INK, size: 23 })] })],
  })),
];

const doc = new Document({
  creator: "AVAERD",
  title: "AVAERD User Guide",
  description: `User guide for AVAERD ${version}`,
  styles: {
    default: { document: { run: { font: FONT, size: 22, color: INK } } },
    paragraphStyles: [
      { id: "Heading1", name: "Heading 1", basedOn: "Normal", next: "Normal", quickFormat: true, run: { font: FONT, size: 36, bold: true, color: ACCENT }, paragraph: { spacing: { before: 120, after: 200 }, keepNext: true, outlineLevel: 0 } },
      { id: "Heading2", name: "Heading 2", basedOn: "Normal", next: "Normal", quickFormat: true, run: { font: FONT, size: 28, bold: true, color: INK }, paragraph: { spacing: { before: 280, after: 120 }, keepNext: true, outlineLevel: 1 } },
      { id: "Heading3", name: "Heading 3", basedOn: "Normal", next: "Normal", quickFormat: true, run: { font: FONT, size: 23, bold: true, color: INK }, paragraph: { spacing: { before: 200, after: 80 }, keepNext: true, outlineLevel: 2 } },
    ],
  },
  numbering: { config: numberings },
  sections: [{
    properties: { page: { size: { width: 12240, height: 15840 }, margin: { top: 1440, right: 1440, bottom: 1440, left: 1440 } }, titlePage: true },
    headers: {
      default: new Header({ children: [new Paragraph({ alignment: AlignmentType.RIGHT, children: [new TextRun({ text: "AVAERD · User Guide", size: 16, color: MUTED })] })] }),
      first: new Header({ children: [new Paragraph({ children: [] })] }),
    },
    footers: {
      default: new Footer({ children: [new Paragraph({ alignment: AlignmentType.CENTER, children: [new TextRun({ children: ["Page ", PageNumber.CURRENT, " of ", PageNumber.TOTAL_PAGES], size: 16, color: MUTED })] })] }),
      first: new Footer({ children: [new Paragraph({ children: [] })] }),
    },
    children: [...titlePage, ...body],
  }],
});

Packer.toBuffer(doc).then((buf) => {
  fs.writeFileSync(out, buf);
  console.log(`Wrote ${out}: ${chapter} chapters, ${figure} figures.`);
});
