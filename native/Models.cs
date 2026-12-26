using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AgentIsland;

static class Json
{
    internal static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true, PropertyNameCaseInsensitive = true };
    public static string Write(object? value) => JsonSerializer.Serialize(value, Options);
    public static T? Read<T>(string value) => JsonSerializer.Deserialize<T>(value, Options);
    public static string Text(this JsonNode? node, string key, string fallback = "") => node?[key]?.ToString() ?? fallback;
    public static double Number(this JsonNode? node, string key, double fallback = 0) => double.TryParse(node.Text(key), out var n) ? n : fallback;
    public static bool Bool(this JsonNode? node, string key, bool fallback = false) => bool.TryParse(node.Text(key), out var b) ? b : fallback;
    public static string Now => DateTimeOffset.UtcNow.ToString("o");
    public static void AtomicWrite(string path, object value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".native.tmp";
        File.WriteAllText(temp, Write(value));
        File.Move(temp, path, true);
    }
}

sealed class Placement
{
    public string Mode { get; set; } = "top";
    public double Ratio { get; set; } = .5;
    public double? X { get; set; }
    public double? Y { get; set; }
    public string? DisplayId { get; set; }
}

sealed class Settings
{
    public bool CaptureWindowsNotifications { get; set; }
    public bool DismissCapturedNotifications { get; set; }
    public bool AutoHide { get; set; } = true;
    public bool StartWithWindows { get; set; }
    public bool WarnLowLimits { get; set; } = true;
    public bool WarnLowMemory { get; set; } = true;
    public int Port { get; set; } = 17321;
    public int EdgeOffset { get; set; } = 4;
    public Placement Placement { get; set; } = new();
    // Folder the agent-island-bridge mod writes to, as Windows sees it. Empty: off.
    public string ClaudeBridgeDirectory { get; set; } = "";
    // Preserve legacy fields when saving settings shared with the rollback build.
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

sealed record QuotaWindow(string Id, double UsedPercent, double RemainingPercent, double? WindowMinutes, double? ResetsAt, bool Reset = false);
sealed record Usage(string AgentId, string Label, bool Available, QuotaWindow[] Windows, string UpdatedAt, string Source = "codex-session-log")
{
    public double? UsedPercent => Windows.FirstOrDefault()?.UsedPercent;
    public double? RemainingPercent => Windows.FirstOrDefault()?.RemainingPercent;
}

// One conversation at work: where, on what, and since when (unknown if it began before the island did).
sealed record TaskLine(string Id, string Project, string Text, string Status, DateTime? Since);
sealed record TaskState(string Status, string Label, string Title, string Message, string TaskId = "", string SessionId = "", int ActiveCount = 0)
{
    public TaskLine[] Tasks { get; init; } = Array.Empty<TaskLine>();
}
sealed record Agent(string Id, string Label, string Glyph, int[] ProcessIds, string[] FocusProcessNames, TaskState TaskState)
{
    public int ProcessCount => ProcessIds.Length;
}
sealed record Target(string[] ProcessNames, int[]? ProcessIds = null, string? AppUserModelId = null, string? Url = null);

sealed class IslandEvent
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Source { get; set; } = "generic";
    public string SourceLabel { get; set; } = "Agent";
    public string SourceGlyph { get; set; } = "AI";
    public string Type { get; set; } = "notification";
    public string Title { get; set; } = "Agent 通知";
    public string Message { get; set; } = "";
    public string Detail { get; set; } = "";
    public string TaskId { get; set; } = "";
    public bool Silent { get; set; }
    public string Timestamp { get; set; } = Json.Now;
    public List<Choice> Actions { get; set; } = new();
    public JsonObject Context { get; set; } = new();
}
sealed record Choice(string Id, string Label, string Style = "secondary");
sealed class Decision
{
    public string Id => Event.Id;
    public required IslandEvent Event { get; init; }
    public string Status { get; set; } = "pending";
    public string? Choice { get; set; }
    public string? Label { get; set; }
    public string CreatedAt => Event.Timestamp;
    public string? RespondedAt { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public System.Threading.Tasks.TaskCompletionSource<Decision> Completion { get; } = new(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
}
