using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace RiveTT.Tests.Tools;

public class ToolCatalogParitySourceTests
{
    // Typed MCP aliases that intentionally compose an existing generic plugin
    // tool rather than requiring a duplicate IRiveTTTool implementation.
    private static readonly HashSet<string> ComposedAliases = new(StringComparer.Ordinal)
    {
        "create_wall",
        "create_door",
        "create_window"
    };

    /// <summary>
    /// MCP tools answered by the server alone, never forwarded to Revit. Each one needs a
    /// reason; anything else without a plugin counterpart is a bug.
    /// </summary>
    private static readonly Dictionary<string, string> ServerOnlyTools = new(StringComparer.Ordinal)
    {
        ["list_revit_sessions"] = "discovers Revit processes in the server",
        ["select_revit_session"] = "selects the server routing target without calling Revit",
        ["test_image_relay"] = "checks that the MCP client relays images; must work with no Revit at all",
        ["validate_spec"] = "checks a dwelling design (JSON) against the rules before anything is built; pure computation, no model"
    };

    [Fact]
    public void ServerOnlyToolsNeverReachRevit()
    {
        var sources = ReadCsFiles("RiveTT.Server", "Tools").Select(File.ReadAllText).ToList();
        foreach (var (tool, reason) in ServerOnlyTools)
        {
            Assert.False(string.IsNullOrWhiteSpace(reason));
            var body = sources
                .Select(source => source.Split($"McpServerTool(Name = \"{tool}\")"))
                .Where(parts => parts.Length > 1)
                .Select(parts => parts[1].Split("[McpServerTool")[0])
                .SingleOrDefault();
            Assert.True(body != null, $"server-only tool {tool} is not published");
            Assert.DoesNotContain("ExecuteAsync(", body!);
        }
    }

    private static string ProjectPath(string project, params string[] relativeParts)
    {
        var parts = new List<string> { "..", "..", "..", "..", project };
        parts.AddRange(relativeParts);
        return Path.GetFullPath(Path.Combine(parts.ToArray()));
    }

    private static IEnumerable<string> ReadCsFiles(string project, params string[] relativeParts)
    {
        var root = ProjectPath(project, relativeParts);
        if (!Directory.Exists(root)) return Enumerable.Empty<string>();
        return Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories);
    }

    private static HashSet<string> ExtractNames(IEnumerable<string> files, Regex pattern)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            var source = File.ReadAllText(file);
            foreach (Match match in pattern.Matches(source))
                names.Add(match.Groups[1].Value);
        }
        return names;
    }

    [Fact]
    public void EveryMcpServerTool_HasARegisteredPluginTool()
    {
        var mcpNames = ExtractNames(
            ReadCsFiles("RiveTT.Server", "Tools"),
            new Regex(@"McpServerTool\(Name\s*=\s*""([^""]+)"""));

        var pluginFiles = ReadCsFiles("RiveTT.Tools")
            .Concat(ReadCsFiles("RiveTT.Plugin"));
        // Match the Name property in any common shape so a tool cannot silently
        // escape the parity check: expression-bodied (=> "x") or a property with
        // an initializer ({ get; } = "x" / { get; set; } = "x"). Over-matching
        // non-tool Name members is harmless — it only adds to the allowed set.
        var pluginNames = ExtractNames(
            pluginFiles,
            new Regex(@"public\s+string\s+Name\s*(?:=>\s*|\{[^}]*\}\s*=\s*)""([^""]+)"""));

        Assert.NotEmpty(mcpNames);
        Assert.NotEmpty(pluginNames);

        var missing = mcpNames
            .Where(name => !pluginNames.Contains(name) && !ComposedAliases.Contains(name)
                           && !ServerOnlyTools.ContainsKey(name))
            .OrderBy(name => name)
            .ToList();

        Assert.True(missing.Count == 0,
            "MCP server tools without matching IRiveTTTool registry names: " +
            string.Join(", ", missing));
    }
}
