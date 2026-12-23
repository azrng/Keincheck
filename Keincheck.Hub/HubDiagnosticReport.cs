using System.Runtime.InteropServices;
using System.Text.Json;
using Keincheck.Protocol;

namespace Keincheck.Hub;

/// <summary>Creates a bounded diagnostic snapshot without credentials or UI input data.</summary>
internal static class HubDiagnosticReport
{
    private const int MaxAuditEntries = 100;

    internal static string Create(IClientBroker? broker, HubAuditLog? audit, bool remoteListening)
    {
        var clients = broker?.ListKnownClients() ?? Array.Empty<ClientInfo>();
        var events = audit?.Snapshot() ?? Array.Empty<AuditEntry>();
        var report = new
        {
            schemaVersion = 1,
            generatedUtc = DateTimeOffset.UtcNow,
            hub = new
            {
                version = HubMetaTools.ResolveHubAssemblyVersion(),
                protocolVersion = ProtocolVersion.Current,
                protocolMinimum = ProtocolVersion.Minimum,
                os = RuntimeInformation.OSDescription,
                architecture = RuntimeInformation.ProcessArchitecture.ToString(),
                framework = RuntimeInformation.FrameworkDescription,
                processId = Environment.ProcessId,
                remoteListening,
            },
            clients = clients.Select(c => new
            {
                c.ClientId,
                c.AppId,
                c.DisplayName,
                c.ProcessId,
                c.IsConnected,
                c.OwnsWindows,
                c.ReadOnly,
                transport = c.Transport.ToString(),
                c.CanLaunch,
                c.ClientVersion,
                toolCount = c.Tools.Count,
                c.LastSeenUtc,
            }),
            audit = events.TakeLast(MaxAuditEntries).Select(e => new
            {
                e.TimestampUtc,
                kind = e.Kind.ToString(),
                outcome = e.Outcome.ToString(),
                e.ClientId,
                e.ToolName,
                e.Agent,
            }),
            privacy = new
            {
                excluded = new[]
                {
                    "executable paths and launch arguments",
                    "tool arguments and results",
                    "raw audit error details",
                    "remote endpoints, peer addresses and credential material",
                },
            },
        };

        return JsonSerializer.Serialize(report, new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        });
    }
}
