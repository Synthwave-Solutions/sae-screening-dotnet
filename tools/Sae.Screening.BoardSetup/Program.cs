using System.Net.Http.Json;
using System.Text.Json;
using Sae.Screening.Core;

// Creates the new screening board from resources/board/board.yaml (ADR-19: we build, the team refines).
//   dotnet run --project tools/Sae.Screening.BoardSetup              dry run: prints what it will create
//   MONDAY_TOKEN=... dotnet run --project tools/Sae.Screening.BoardSetup -- --run
// The token is the OAuth access token (after /oauth/monday/start) or a personal API token in a test workspace.
var board = Resources.Yaml<BoardConfig>("board", "board.yaml");
var steps = Plan(board);
if (!args.Contains("--run"))
{
    foreach (var (name, vars) in steps) Console.WriteLine($"{name}: {JsonSerializer.Serialize(vars)}");
    Console.WriteLine($"\n{steps.Count} steps. Run with --run and MONDAY_TOKEN to create the board.");
    return;
}

var token = Environment.GetEnvironmentVariable("MONDAY_TOKEN") ?? throw new InvalidOperationException("MONDAY_TOKEN is not set");
using var http = new HttpClient();
http.DefaultRequestHeaders.Add("Authorization", token);
http.DefaultRequestHeaders.Add("API-Version", Environment.GetEnvironmentVariable("MONDAY_API_VERSION") ?? "2025-04");
string? boardId = null;
foreach (var (name, vars) in steps)
{
    if (boardId is not null) vars["board"] = boardId;
    var query = name switch
    {
        "create_board" => "mutation ($name: String!, $kind: BoardKind!) { create_board(board_name: $name, board_kind: $kind) { id } }",
        _ => "mutation ($board: ID!, $id: String!, $title: String!, $type: ColumnType!, $defaults: JSON) " +
             "{ create_column(board_id: $board, id: $id, title: $title, column_type: $type, defaults: $defaults) { id } }",
    };
    var r = await http.PostAsJsonAsync("https://api.monday.com/v2", new { query, variables = vars });
    var body = await r.Content.ReadFromJsonAsync<JsonElement>();
    if (body.TryGetProperty("errors", out var errors)) { Console.Error.WriteLine($"{name}: {errors}"); return; }
    if (name == "create_board") boardId = body.GetProperty("data").GetProperty("create_board").GetProperty("id").GetString();
    Console.WriteLine($"{name}: ok");
}
Console.WriteLine($"Board created: {boardId}. Put it in Screening:MondayBoardId.");

static List<(string Name, Dictionary<string, object?> Vars)> Plan(BoardConfig b)
{
    var steps = new List<(string, Dictionary<string, object?>)>
    {
        ("create_board", new() { ["name"] = b.BoardName, ["kind"] = b.BoardKind }),
        ("create_column", new()
        {
            ["id"] = b.StageColumn.Id, ["title"] = b.StageColumn.Title, ["type"] = "status",
            ["defaults"] = JsonSerializer.Serialize(new { labels = b.StageColumn.Lanes.Select((l, i) => (i, l)).ToDictionary(x => x.i.ToString(), x => x.l) }),
        }),
    };
    foreach (var c in b.Columns)
        steps.Add(("create_column", new()
        {
            ["id"] = c.Id,
            ["title"] = c.Title,
            ["type"] = c.Type,
            ["defaults"] = c.Labels is { Count: > 0 }
                ? JsonSerializer.Serialize(new { settings = new { labels = c.Labels.Select((l, i) => new { id = i + 1, name = l }) } })
                : null,
        }));
    return steps;
}

public sealed class BoardConfig
{
    public string BoardName { get; set; } = "";
    public string BoardKind { get; set; } = "private";
    public StageColumn StageColumn { get; set; } = new();
    public List<Column> Columns { get; set; } = [];
}

public sealed class StageColumn { public string Id { get; set; } = "stage"; public string Title { get; set; } = "Stage"; public List<string> Lanes { get; set; } = []; }
public sealed class Column { public string Id { get; set; } = ""; public string Title { get; set; } = ""; public string Type { get; set; } = "text"; public List<string>? Labels { get; set; } }
