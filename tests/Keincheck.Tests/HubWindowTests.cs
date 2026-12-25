using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Keincheck.Hub;
using System.Text.Json;
using Xunit;

namespace Keincheck.Tests;

/// <summary>
/// The hub window's wiring, as opposed to its looks: the "Set up AI assistant" menu raises the
/// same targets the tray does, row actions reach the client the row is showing, the agent
/// banner keeps its text while gaining structure, and audit lines are split without losing
/// anything. Every broker here uses a throwaway known-client store, never the user's.
/// </summary>
[Collection(HeadlessCollection.Name)]
public sealed class HubWindowTests
{
    private readonly HeadlessSession _session;

    public HubWindowTests(HeadlessSession session) => _session = session;

    [Fact]
    public void SetupMenu_OffersTheTrayChoices_AndRaisesTheirTargets() => _session.RunOnUiThread(() =>
    {
        HubStrings.Apply("en");
        var window = new HubWindow(new HubViewModel(NewBroker()));
        var raised = new List<(SetupAction, AgentTarget[])>();
        window.SetupAgentsRequested += (action, targets) => raised.Add((action, targets));

        var button = window.GetLogicalDescendants().OfType<DropDownButton>().Single(b => b.Name == "SetupAgentsButton");
        var items = ((MenuFlyout)button.Flyout!).Items.OfType<MenuItem>().ToList();
        // Two action groups ("Add" then "Remove"), each headed by a disabled row over the five client choices.
        var headers = items.Where(i => !i.IsEnabled).Select(i => (string)i.Header!).ToList();
        Assert.Equal(new[] { "Add", "Remove" }, headers);
        var clients = new[] { "Claude Code", "Claude Desktop", "Kimi Code", "omp", "All" };
        Assert.Equal(clients.Concat(clients).ToArray(),
            items.Where(i => i.IsEnabled).Select(i => (string)i.Header!).ToArray());

        foreach (var item in items.Where(i => i.IsEnabled))
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

        var perGroup = new[]
        {
            new[] { AgentTarget.ClaudeCode },
            new[] { AgentTarget.ClaudeDesktop },
            new[] { AgentTarget.KimiCode },
            new[] { AgentTarget.Omp },
            new[] { AgentTarget.ClaudeCode, AgentTarget.ClaudeDesktop, AgentTarget.KimiCode, AgentTarget.Omp },
        };
        Assert.Equal(
            new[] { SetupAction.Configure, SetupAction.Configure, SetupAction.Configure, SetupAction.Configure, SetupAction.Configure,
                    SetupAction.Remove, SetupAction.Remove, SetupAction.Remove, SetupAction.Remove, SetupAction.Remove },
            raised.Select(r => r.Item1));
        Assert.Equal(perGroup.Concat(perGroup).ToArray(), raised.Select(r => r.Item2).ToArray());
    });

    [Fact]
    public void FirstRunSetupOffer_ExplainsAndOffersAllSupportedClients()
    {
        HubStrings.Apply("zh-CN");
        Assert.Contains("Claude Code, Claude Desktop, Kimi Code, and omp", AgentSetupUi.FirstRunIntro, StringComparison.Ordinal);
        Assert.Equal("设置支持的 AI 客户端", HubStrings.Get(AgentSetupUi.FirstRunButton));
        Assert.Equal(new[] { AgentTarget.ClaudeCode, AgentTarget.ClaudeDesktop, AgentTarget.KimiCode, AgentTarget.Omp }, AgentSetupUi.AllTargets);
    }

    [Fact]
    public void ClientRow_ActsOnTheClientItCurrentlyShows() => _session.RunOnUiThread(() =>
    {
        HubStrings.Apply("en");
        var broker = NewBroker("firstapp", "secondapp");
        var vm = new HubViewModel(broker);
        var window = new HubWindow(vm);
        var first = vm.Clients.Single(c => c.ClientId == "firstapp#1");
        var second = vm.Clients.Single(c => c.ClientId == "secondapp#1");

        // A recycled row control: built for one client, then handed another.
        var row = window.BuildClientRow();
        row.DataContext = first;
        row.DataContext = second;

        var makeActive = row.GetLogicalDescendants().OfType<Button>().Single(b => (b.Content as string) == "Make active");
        makeActive.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("secondapp#1", broker.DefaultClientId);

        var readOnly = row.GetLogicalDescendants().OfType<CheckBox>().Single();
        readOnly.IsChecked = true;
        Assert.True(broker.ClientStatus("secondapp#1")!.ReadOnly);
        Assert.False(broker.ClientStatus("firstapp#1")!.ReadOnly);
    });

    [Fact]
    public void DiagnosticReport_IncludesUsefulStateButExcludesSensitiveValues()
    {
        var broker = NewBroker("diagnostic-app");
        var audit = new HubAuditLog();
        audit.Add(new AuditEntry
        {
            TimestampUtc = DateTimeOffset.UtcNow,
            ClientId = "diagnostic-app#1",
            ToolName = "type_text",
            Outcome = AuditOutcome.Error,
            Error = "private-raw-error-marker",
        });

        var report = HubDiagnosticReport.Create(broker, audit, remoteListening: true);
        using var doc = JsonDocument.Parse(report);
        var root = doc.RootElement;
        Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
        Assert.True(root.GetProperty("hub").GetProperty("remoteListening").GetBoolean());
        Assert.Equal("diagnostic-app#1", root.GetProperty("clients")[0].GetProperty("clientId").GetString());
        Assert.Equal(1, root.GetProperty("audit").GetArrayLength());
        Assert.Contains("type_text", root.GetProperty("audit")[0].GetProperty("toolName").GetString());
        Assert.DoesNotContain("private-raw-error-marker", report, StringComparison.Ordinal);
        Assert.DoesNotContain("ExecutablePath", report, StringComparison.Ordinal);
        Assert.DoesNotContain("launch-profile", report, StringComparison.Ordinal);
    }

    [Fact]
    public void ClientRow_ExposesRemoveRecordOnlyForOfflineClient() => _session.RunOnUiThread(() =>
    {
        HubStrings.Apply("en");
        var broker = NewBroker("offline", "online");
        broker.SetReadOnly("online#1", false);
        var vm = new HubViewModel(broker);
        var window = new HubWindow(vm);
        var offlineRow = window.BuildClientRow();
        offlineRow.DataContext = vm.Clients.Single(c => c.ClientId == "offline#1");
        var onlineInfo = vm.Clients.Single(c => c.ClientId == "online#1").Info with { IsConnected = true };
        var onlineRow = window.BuildClientRow();
        onlineRow.DataContext = new ClientRow(onlineInfo, false);

        var offlineMore = offlineRow.GetLogicalDescendants().OfType<Button>().Single(b => (b.Content as string) == "⋯");
        var onlineMore = onlineRow.GetLogicalDescendants().OfType<Button>().Single(b => (b.Content as string) == "⋯");
        Assert.Equal("More actions", ToolTip.GetTip(offlineMore));
        Assert.Equal("More actions", ToolTip.GetTip(onlineMore));
        Assert.True(offlineMore.IsEnabled);
        Assert.True(onlineMore.IsEnabled);
        Assert.False(vm.Clients.Single(c => c.ClientId == "offline#1").IsConnected);
        Assert.True(((ClientRow)onlineRow.DataContext!).IsConnected);
    });

    [Fact]
    public void ApplySessions_KeepsTheBannerText_AndListsEachAgent() => _session.RunOnUiThread(() =>
    {
        HubStrings.Apply("en");
        var vm = new HubViewModel(NewBroker("myapp"));
        var t0 = DateTimeOffset.UtcNow;

        vm.ApplySessions(new[]
        {
            new HubSessionInfo(Guid.NewGuid(), "kimi-code-1", null, false, t0.AddMinutes(-1)),
            new HubSessionInfo(Guid.NewGuid(), "claude-code-1", "myapp#1", false, t0.AddMinutes(-5)),
            new HubSessionInfo(Guid.NewGuid(), "", "myapp#1", false, t0),
        });

        Assert.Equal(
            string.Join(Environment.NewLine,
                "claude-code-1 → myapp",
                "kimi-code-1 → (no client selected)",
                "connecting… → myapp"),
            vm.DrivingText);
        Assert.Equal(
            new[]
            {
                new AgentLink("claude-code-1", "myapp#1", "myapp"),
                new AgentLink("kimi-code-1", null, null),
                new AgentLink("connecting…", "myapp#1", "myapp"),
            },
            vm.Agents);

        vm.ApplySessions(Array.Empty<HubSessionInfo>());
        Assert.Equal("No AI agent connected.", vm.DrivingText);
        Assert.Empty(vm.Agents);
    });

    [Theory]
    [InlineData("12:00:01  ✓ [claude-code-1] myapp#1  click", "12:00:01", "✓", "[claude-code-1] myapp#1  click", "ok")]
    [InlineData("12:00:02  ✗ myapp#1  click  — boom", "12:00:02", "✗", "myapp#1  click  — boom", "danger")]
    [InlineData("12:00:03  → myapp#1  get_text", "12:00:03", "→", "myapp#1  get_text", "accent")]
    [InlineData("12:00:04  ! launch 'myapp#1' failed: nope", "12:00:04", "!", "launch 'myapp#1' failed: nope", "warn")]
    [InlineData("12:00:05  [attach] @MACHINENAME attached", "12:00:05", "·", "[attach] @MACHINENAME attached", "muted")]
    [InlineData("not an audit line", "", "", "not an audit line", null)]
    public void ParseAuditLine_SplitsWithoutDropping(string line, string time, string mark, string body, string? tone)
    {
        var parsed = HubWindow.ParseAuditLine(line);
        Assert.Equal((time, mark, body, tone), parsed);
    }

    [Fact]
    public void ParseAuditLine_ReadsWhatTheAuditLogWrites()
    {
        var entry = new AuditEntry
        {
            TimestampUtc = DateTimeOffset.UtcNow,
            ClientId = "myapp#1",
            ToolName = "click",
            Outcome = AuditOutcome.Error,
            Error = "No control matches 'Button#Save'.",
            Agent = "claude-code-1",
        };

        var (time, mark, body, tone) = HubWindow.ParseAuditLine(entry.Summary);

        Assert.Equal(entry.TimestampUtc.ToLocalTime().ToString("HH:mm:ss"), time);
        Assert.Equal("✗", mark);
        Assert.Equal("danger", tone);
        Assert.Contains("No control matches 'Button#Save'.", body, StringComparison.Ordinal);
    }

    /// <summary>A broker that knows the given apps (offline), backed by a temp store file.</summary>
    private static PipeClientBroker NewBroker(params string[] appIds)
    {
        var path = Path.Combine(Path.GetTempPath(), $"keincheck-hubwindow-test-{Guid.NewGuid():N}.json");
        if (appIds.Length > 0)
        {
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(
                appIds.Select(id => new KnownClientProfile { AppId = id, LastSeenUtc = DateTimeOffset.UtcNow }).ToList()));
        }
        return new PipeClientBroker(
            new BrokerOptions { PipeName = $"keincheck-hubwindow-test-{Guid.NewGuid():N}" },
            KnownClientStore.Open(path));
    }
}
