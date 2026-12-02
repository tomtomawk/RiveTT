using Newtonsoft.Json.Linq;
using RiveTT.Server.Connection;
using Xunit;

namespace RiveTT.Tests.Server;

public class MultiSessionTests
{
    private static RevitSessionRecord Session(int id, string started) => new()
        { ProcessId = id, PipeName = $"RiveTT.Revit.{id}", StartedAtUtc = started };

    [Fact]
    public async Task SelectionPersistsAndMissingSessionNeverFallsBack()
    {
        var sessions = new List<RevitSessionRecord> { Session(1, "a"), Session(2, "b") };
        var manager = new RevitConnectionManager(() => sessions);
        Assert.True((await manager.SelectSessionAsync(1))["success"]!.Value<bool>());
        Assert.False((await manager.SelectSessionAsync(42))["success"]!.Value<bool>());
        Assert.Equal(1, (await manager.ListSessionsAsync())["selectedProcessId"]!.Value<int>());
        sessions.RemoveAt(0);
        var error = await manager.ExecuteAsync("anything", new JObject());
        Assert.Equal("RevitSessionUnavailable", error["error"]!["code"]!.Value<string>());
        Assert.False(error["error"]!["modelChanged"]!.Value<bool>());
        Assert.True((await manager.SelectSessionAsync(2))["success"]!.Value<bool>());
    }

    [Fact]
    public async Task ReusedProcessIdDoesNotRestoreOldSelection()
    {
        var sessions = new List<RevitSessionRecord> { Session(1, "old") };
        var manager = new RevitConnectionManager(() => sessions);
        await manager.SelectSessionAsync(1);
        sessions[0] = Session(1, "new");
        var result = await manager.ExecuteAsync("anything", new JObject());
        Assert.Equal("RevitSessionUnavailable", result["error"]!["code"]!.Value<string>());
        Assert.False((await manager.ListSessionsAsync())["sessions"]![0]!["selected"]!.Value<bool>());
    }
}
