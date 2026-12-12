using System.IO.Pipelines;
using System.Text.Json;
using AVAERD.Mcp;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace AVAERD.Tests;

/// <summary>The MCP server: its tools called directly, and one session over the real protocol.</summary>
public class McpTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("avaerd-mcp-").FullName;

    public McpTests() => File.Copy(SchemaTests.ShopDb, Path.Combine(_root, "shop.db"));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task ToolsReadExplainAndExport()
    {
        var tools = new ErdTools(_root);
        Assert.Throws<InvalidOperationException>(() => tools.SchemaOverview());

        var overview = JsonDocument.Parse(await tools.OpenFile("shop.db")).RootElement;
        Assert.Equal(18, overview.GetProperty("tables").GetInt32());
        Assert.Equal("main.customers (4)", overview.GetProperty("most_referred_to")[0].GetString());
        Assert.Contains("main.import_staging", overview.GetProperty("no_primary_key").EnumerateArray().Select(e => e.GetString()));

        var orders = JsonDocument.Parse(tools.DescribeTable("orders")).RootElement;
        Assert.Equal(6, orders.GetProperty("columns").GetArrayLength());
        Assert.Contains("zero or one parent", orders.GetProperty("refers_to").EnumerateArray().Select(r => r.GetProperty("cardinality").GetString()).First(c => c!.StartsWith("zero")));

        Assert.Contains("JOIN \"orders\" t1", tools.FindJoinPath("payments", "customers"));
        Assert.Contains("likely", tools.FindJoinPath("audit_log", "orders"));

        var m = tools.GetMermaid(["orders"], include_neighbours: true);
        Assert.Contains("customers ||--o{ orders", m);
        Assert.DoesNotContain("stock {", m);

        Assert.StartsWith("Wrote out/orders.svg: 8 tables", await tools.ExportDiagram("out/orders.svg", ["orders"], include_neighbours: true, detail: "keys_only"));
        Assert.True(File.Exists(Path.Combine(_root, "out", "orders.svg")));
        await tools.ExportDiagram("all.erd");
        Assert.Contains("\"main.orders\"", await File.ReadAllTextAsync(Path.Combine(_root, "all.erd")));
        Assert.Equal(18, JsonDocument.Parse(await tools.OpenFile("all.erd")).RootElement.GetProperty("tables").GetInt32());
    }

    [Fact]
    public async Task PathsStayInTheWorkingFolder()
    {
        var tools = new ErdTools(_root);
        await tools.OpenFile("shop.db");
        await Assert.ThrowsAsync<ArgumentException>(() => tools.ExportDiagram("../escape.svg"));
        await Assert.ThrowsAsync<ArgumentException>(() => tools.OpenFile("/etc/passwd"));
        await Assert.ThrowsAsync<ArgumentException>(() => tools.OpenDatabase("sqlite", "Data Source=../other.db"));
        await Assert.ThrowsAsync<ArgumentException>(() => tools.ExportDiagram("x.png"));
    }

    [Fact]
    public async Task ServesTheProtocol()
    {
        var toServer = new Pipe();
        var toClient = new Pipe();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var server = ErdServer.RunAsync(toServer.Reader.AsStream(), toClient.Writer.AsStream(), _root, stop.Token);
        await using (var client = await McpClient.CreateAsync(new StreamClientTransport(toServer.Writer.AsStream(), toClient.Reader.AsStream()), cancellationToken: stop.Token))
        {
            Assert.Equal("AVAERD", client.ServerInfo!.Name);
            Assert.Contains("entity-relationship", client.ServerInstructions);
            var names = (await client.ListToolsAsync(cancellationToken: stop.Token)).Select(t => t.Name).Order().ToList();
            Assert.Equal(["check_health", "describe_table", "export_diagram", "find_join_path", "get_mermaid", "list_relationships", "list_tables", "open_database", "open_file", "schema_overview"], names);

            var opened = await client.CallToolAsync("open_database", new Dictionary<string, object?> { ["engine"] = "SQLite", ["connection_string"] = "Data Source=shop.db" }, cancellationToken: stop.Token);
            Assert.NotEqual(true, opened.IsError);
            var path = await client.CallToolAsync("find_join_path", new Dictionary<string, object?> { ["from_table"] = "stock", ["to_table"] = "regions" }, cancellationToken: stop.Token);
            Assert.Contains("main.stock → main.", Assert.IsType<TextContentBlock>(path.Content[0]).Text);
            var bad = await client.CallToolAsync("describe_table", new Dictionary<string, object?> { ["table"] = "nope" }, cancellationToken: stop.Token);
            Assert.True(bad.IsError);
        }
        toServer.Writer.Complete();
        await stop.CancelAsync();
        try { await server; } catch (OperationCanceledException) { }
    }
}
