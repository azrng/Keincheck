using System.Text.Json;
using System.Text.Json.Nodes;
using Keincheck.Hub;
using Xunit;

namespace Keincheck.Tests;

/// <summary>
/// Unit tests for <see cref="AgentMcpSetup.AddServer"/> — the pure, safe-merge config transform
/// that registers the <c>keincheck-hub</c> stdio server in an AI client's config without
/// clobbering existing servers or unrelated keys. Both config flavors are covered: Claude's
/// explicit <c>"type": "stdio"</c> and Kimi's, which infers stdio from <c>command</c>.
/// </summary>
public sealed class AgentMcpSetupTests
{
    private const string Name = AgentMcpSetup.ServerName;
    private const string Exe = @"C:\Program Files\Keincheck\keincheck-connect.exe";

    [Fact]
    public void Claude_Desktop_Config_Path_Is_Where_The_App_Actually_Reads_It()
    {
        var path = AgentMcpSetup.TargetPath(AgentTarget.ClaudeDesktop);

        Assert.EndsWith(Path.Combine("Claude", "claude_desktop_config.json"), path);

        // macOS is the case worth pinning: .NET maps SpecialFolder.ApplicationData to
        // ~/.config there (the XDG convention), but a Mac app keeps its config under
        // ~/Library/Application Support — so the generic path writes a file Claude never reads.
        if (OperatingSystem.IsMacOS())
            Assert.Contains(Path.Combine("Library", "Application Support"), path);
    }

    [Fact]
    public void Omp_Config_Path_Uses_User_Scoped_Agent_Directory()
    {
        var path = AgentMcpSetup.TargetPath(AgentTarget.Omp);
        Assert.EndsWith(Path.Combine(".omp", "agent", "mcp.json"), path, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Adds_Server_To_Empty_Config()
    {
        var (json, outcome) = AgentMcpSetup.AddServer(null, Name, Exe);

        Assert.Equal(ConfigOutcome.Added, outcome);
        var entry = ServerEntry(json, Name);
        Assert.Equal("stdio", entry["type"]!.GetValue<string>());
        Assert.Equal(Exe, entry["command"]!.GetValue<string>());
        Assert.IsType<JsonArray>(entry["args"]);
        Assert.Empty((JsonArray)entry["args"]!);
    }

    [Fact]
    public void Preserves_Existing_Servers_And_Top_Level_Keys()
    {
        var existing = """
        {
          "numCompletions": 42,
          "mcpServers": {
            "other-server": { "type": "stdio", "command": "C:\\other.exe", "args": ["--x"] }
          }
        }
        """;

        var (json, outcome) = AgentMcpSetup.AddServer(existing, Name, Exe);

        Assert.Equal(ConfigOutcome.Added, outcome);
        var root = JsonNode.Parse(json) as JsonObject;
        Assert.Equal(42, root!["numCompletions"]!.GetValue<int>());          // unrelated key kept
        var servers = (JsonObject)root["mcpServers"]!;
        Assert.True(servers.ContainsKey("other-server"));                     // sibling server kept
        Assert.Equal("C:\\other.exe", ServerEntry(json, "other-server")["command"]!.GetValue<string>());
        Assert.Equal(Exe, ServerEntry(json, Name)["command"]!.GetValue<string>());
    }

    [Fact]
    public void Re_Adding_Same_Command_Is_Idempotent()
    {
        var (first, _) = AgentMcpSetup.AddServer(null, Name, Exe);
        var (_, outcome) = AgentMcpSetup.AddServer(first, Name, Exe);

        Assert.Equal(ConfigOutcome.AlreadyCurrent, outcome);
    }

    [Fact]
    public void Updates_When_The_Command_Path_Changed()
    {
        var (first, _) = AgentMcpSetup.AddServer(null, Name, @"C:\old\keincheck-connect.exe");
        var (json, outcome) = AgentMcpSetup.AddServer(first, Name, Exe);

        Assert.Equal(ConfigOutcome.Updated, outcome);
        Assert.Equal(Exe, ServerEntry(json, Name)["command"]!.GetValue<string>());
    }

    [Fact]
    public void Preserves_User_Added_Fields_On_The_Entry()
    {
        var existing = $$"""
        {
          "mcpServers": {
            "{{Name}}": { "type": "stdio", "command": "C:\\old.exe", "args": ["--keep"], "env": { "A": "1" } }
          }
        }
        """;

        var (json, outcome) = AgentMcpSetup.AddServer(existing, Name, Exe);

        Assert.Equal(ConfigOutcome.Updated, outcome);
        var entry = ServerEntry(json, Name);
        Assert.Equal(Exe, entry["command"]!.GetValue<string>());              // command refreshed
        Assert.Equal("1", ((JsonObject)entry["env"]!)["A"]!.GetValue<string>()); // env preserved
        Assert.Equal("--keep", ((JsonArray)entry["args"]!)[0]!.GetValue<string>()); // args preserved
    }

    [Fact]
    public void Malformed_Existing_Json_Throws_So_The_File_Is_Left_Untouched()
    {
        Assert.ThrowsAny<JsonException>(() => AgentMcpSetup.AddServer("{ not valid json", Name, Exe));
    }

    [Fact]
    public void Omp_Flavor_Writes_No_Type_Field()
    {
        var (json, outcome) = AgentMcpSetup.AddServer(null, Name, Exe, writeTypeField: false);

        Assert.Equal(ConfigOutcome.Added, outcome);
        var entry = ServerEntry(json, Name);
        Assert.Null(entry["type"]);
        Assert.Equal(Exe, (string?)entry["command"]);
    }

    // ---------------------------------------------------------------- Kimi flavor

    [Fact]
    public void Kimi_Flavor_Writes_No_Type_Field()
    {
        var (json, outcome) = AgentMcpSetup.AddServer(null, Name, Exe, writeTypeField: false);

        Assert.Equal(ConfigOutcome.Added, outcome);
        var entry = ServerEntry(json, Name);
        Assert.False(entry.ContainsKey("type"));      // Kimi infers stdio from `command`
        Assert.Equal(Exe, entry["command"]!.GetValue<string>());
        Assert.Empty((JsonArray)entry["args"]!);
    }

    [Fact]
    public void Kimi_Flavor_Is_Idempotent()
    {
        var (first, _) = AgentMcpSetup.AddServer(null, Name, Exe, writeTypeField: false);
        var (_, outcome) = AgentMcpSetup.AddServer(first, Name, Exe, writeTypeField: false);

        Assert.Equal(ConfigOutcome.AlreadyCurrent, outcome);
    }

    [Fact]
    public void Kimi_Flavor_Preserves_Extra_Fields_While_Refreshing_The_Command()
    {
        var existing = $$"""
        {
          "mcpServers": {
            "{{Name}}": { "command": "C:\\old.exe", "transport": "sse", "cwd": "C:\\work" }
          }
        }
        """;

        var (json, outcome) = AgentMcpSetup.AddServer(existing, Name, Exe, writeTypeField: false);

        Assert.Equal(ConfigOutcome.Updated, outcome);
        var entry = ServerEntry(json, Name);
        Assert.Equal(Exe, entry["command"]!.GetValue<string>());               // command refreshed
        Assert.Equal("sse", entry["transport"]!.GetValue<string>());           // stray field kept
        Assert.Equal("C:\\work", entry["cwd"]!.GetValue<string>());            // user field kept
        Assert.False(entry.ContainsKey("type"));                               // still no type
    }

    // ---------------------------------------------------------------- removal

    [Fact]
    public void Remove_Deletes_The_Entry_And_Preserves_Everything_Else()
    {
        var existing = $$"""
        {
          "numCompletions": 42,
          "mcpServers": {
            "other-server": { "type": "stdio", "command": "C:\\other.exe", "args": ["--x"] },
            "{{Name}}": { "type": "stdio", "command": "{{Exe.Replace("\\", "\\\\")}}", "args": [] }
          }
        }
        """;

        var (json, outcome) = AgentMcpSetup.RemoveServer(existing, Name);

        Assert.Equal(ConfigOutcome.Removed, outcome);
        var root = JsonNode.Parse(json) as JsonObject;
        Assert.Equal(42, root!["numCompletions"]!.GetValue<int>());              // unrelated key kept
        Assert.False(((JsonObject)root["mcpServers"]!).ContainsKey(Name));       // entry gone
        Assert.Equal("C:\\other.exe", ServerEntry(json, "other-server")["command"]!.GetValue<string>()); // sibling kept
    }

    [Fact]
    public void Remove_On_Config_Without_Entry_Is_A_NoOp()
    {
        const string original = """{ "numCompletions": 1, "mcpServers": { "other": { "command": "x" } } }""";

        var (json, outcome) = AgentMcpSetup.RemoveServer(original, Name);

        Assert.Equal(ConfigOutcome.NotConfigured, outcome);
        Assert.Equal(original, json);                                            // echoed back untouched
    }

    [Fact]
    public void Remove_On_Missing_Or_Empty_Config_Is_A_NoOp()
    {
        Assert.Equal(ConfigOutcome.NotConfigured, AgentMcpSetup.RemoveServer(null, Name).Outcome);
        Assert.Equal(ConfigOutcome.NotConfigured, AgentMcpSetup.RemoveServer("", Name).Outcome);
    }

    [Fact]
    public void Remove_Malformed_Existing_Json_Throws_So_The_File_Is_Left_Untouched()
    {
        Assert.ThrowsAny<JsonException>(() => AgentMcpSetup.RemoveServer("{ not valid json", Name));
    }

    [Fact]
    public void Remove_Roundtrips_Add()
    {
        var (added, _) = AgentMcpSetup.AddServer(null, Name, Exe);
        var (json, outcome) = AgentMcpSetup.RemoveServer(added, Name);

        Assert.Equal(ConfigOutcome.Removed, outcome);
        var root = JsonNode.Parse(json) as JsonObject;
        Assert.False(((JsonObject)root!["mcpServers"]!).ContainsKey(Name));
    }

    [Fact]
    public void RemoveAt_Rewrites_The_File_Only_When_The_Entry_Was_There()
    {
        var dir = Directory.CreateTempSubdirectory("kc-remove-").FullName;
        try
        {
            var path = Path.Combine(dir, "mcp.json");
            const string original = """{ "mcpServers": { "keincheck-hub": { "command": "C:\\any.exe", "args": [] } } }""";
            File.WriteAllText(path, original);

            var removed = AgentMcpSetup.RemoveAt(path, AgentTarget.Omp);
            Assert.Equal(ConfigOutcome.Removed, removed.Outcome);
            Assert.False(((JsonObject)JsonNode.Parse(File.ReadAllText(path))!["mcpServers"]!).ContainsKey(Name));

            // A second removal finds nothing and must not rewrite the file.
            var before = File.ReadAllText(path);
            var again = AgentMcpSetup.RemoveAt(path, AgentTarget.Omp);
            Assert.Equal(ConfigOutcome.NotConfigured, again.Outcome);
            Assert.Equal(before, File.ReadAllText(path));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void RemoveAt_Leaves_A_Malformed_File_Untouched_And_Reports_Failure()
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("kc-remove-").FullName, "mcp.json");
        try
        {
            File.WriteAllText(path, "{ not valid json");

            var result = AgentMcpSetup.RemoveAt(path, AgentTarget.Omp);

            Assert.Equal(ConfigOutcome.Failed, result.Outcome);
            Assert.Equal("{ not valid json", File.ReadAllText(path));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        }
    }

    [Theory]
    [InlineData("/tmp/.mount_KeinchFNHgdC/usr/bin/keincheck-connect", true)]
    [InlineData("/var/tmp/custom/.mount_KeinchAbc123/usr/bin/keincheck-connect", true)] // $TMPDIR moved
    [InlineData("/home/user/.local/share/Keincheck/bin/keincheck-connect", false)]
    [InlineData("/opt/keincheck/keincheck-connect", false)]
    [InlineData(Exe, false)]
    public void Recognises_A_Shim_Inside_An_AppImage_Mount(string command, bool expected)
    {
        Assert.Equal(expected, AgentMcpSetup.IsInsideAppImageMount(command));
    }

    [Fact]
    public void Repair_Repoints_An_Entry_Left_Inside_A_Dead_AppImage_Mount()
    {
        // What the Linux hub up to 0.13.0 wrote: a path inside its own FUSE mount, gone as soon
        // as that hub exited.
        var path = Path.Combine(Directory.CreateTempSubdirectory("kc-repair-").FullName, "config.json");
        try
        {
            File.WriteAllText(path, """
            {
              "numCompletions": 7,
              "mcpServers": {
                "keincheck-hub": { "type": "stdio", "command": "/tmp/.mount_KeinchOld123/usr/bin/keincheck-connect", "args": [] },
                "other-server": { "type": "stdio", "command": "/usr/bin/other", "args": ["--x"] }
              }
            }
            """);
            const string stable = "/home/user/.local/share/Keincheck/bin/keincheck-connect";

            var result = AgentMcpSetup.RepairAppImageMountEntryAt(path, AgentTarget.ClaudeCode, stable);

            Assert.NotNull(result);
            Assert.Equal(ConfigOutcome.Updated, result.Value.Outcome);
            var json = File.ReadAllText(path);
            Assert.Equal(stable, ServerEntry(json, Name)["command"]!.GetValue<string>());
            Assert.Equal("/usr/bin/other", ServerEntry(json, "other-server")["command"]!.GetValue<string>());
            Assert.Equal(7, JsonNode.Parse(json)!["numCompletions"]!.GetValue<int>());
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        }
    }

    [Fact]
    public void Repair_Leaves_An_Entry_The_User_Pointed_Elsewhere_Alone()
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("kc-repair-").FullName, "mcp.json");
        try
        {
            const string original = """{ "mcpServers": { "keincheck-hub": { "command": "/opt/custom/keincheck-connect", "args": [] } } }""";
            File.WriteAllText(path, original);

            Assert.Null(AgentMcpSetup.RepairAppImageMountEntryAt(path, AgentTarget.KimiCode, "/somewhere/else"));
            Assert.Equal(original, File.ReadAllText(path));

            // And a client that was never set up is not set up behind the user's back.
            Assert.Null(AgentMcpSetup.RepairAppImageMountEntryAt(
                Path.Combine(Path.GetDirectoryName(path)!, "absent.json"), AgentTarget.ClaudeDesktop, "/somewhere/else"));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        }
    }

    private static JsonObject ServerEntry(string json, string name) =>
        (JsonObject)((JsonObject)((JsonObject)JsonNode.Parse(json)!)["mcpServers"]!)[name]!;
}
