using System.ComponentModel;
using ModelContextProtocol.Server;
using RiveTT.Server.Connection;

namespace RiveTT.Server.Tools;

[McpServerToolType]
public static class SessionTools
{
    [McpServerTool(Name = "list_revit_sessions"), Description("List available Revit processes and the target selected for this MCP server. Select by processId with select_revit_session; inspect get_project_info after selection to identify the document and write lock.")]
    public static async Task<string> ListRevitSessions(RevitConnectionManager revit, CancellationToken ct = default)
        => (await revit.ListSessionsAsync(ct)).ToString();

    [McpServerTool(Name = "select_revit_session"), Description("Select a running Revit process by processId for subsequent calls from this MCP server. The selection persists until changed; if that session closes, calls fail instead of switching to another process. Check get_project_info and the write lock before writing.")]
    public static async Task<string> SelectRevitSession(RevitConnectionManager revit,
        [Description("Process ID returned by list_revit_sessions.")] int processId, CancellationToken ct = default)
        => (await revit.SelectSessionAsync(processId, ct)).ToString();
}
