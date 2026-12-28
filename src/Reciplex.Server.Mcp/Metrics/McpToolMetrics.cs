using System.Diagnostics.Metrics;

namespace Reciplex.Server.Mcp.Metrics;

/// <summary>
/// Metrics for workflow tool invocations routed through the MCP gateway.
/// </summary>
public sealed class McpToolMetrics
{
    /// <summary>
    /// The meter name shared by the MCP tool instruments.
    /// </summary>
    public const string MeterName = "Reciplex.Mcp";

    /// <summary>
    /// The instrument name for workflow tool invocation counts.
    /// </summary>
    public const string InvocationsInstrumentName = "reciplex.mcp.tool.invocations";

    /// <summary>
    /// The instrument name for workflow tool invocation durations.
    /// </summary>
    public const string DurationInstrumentName = "reciplex.mcp.tool.duration";

    /// <summary>
    /// The tag name for the invoked workflow tool name.
    /// </summary>
    public const string ToolNameTag = "gen_ai.tool.name";

    /// <summary>
    /// The tag name for the error type when an invocation fails.
    /// </summary>
    public const string ErrorTypeTag = "error.type";

    /// <summary>
    /// The error type recorded when a workflow tool returns an error result.
    /// </summary>
    public const string ToolErrorType = "tool_error";

    /// <summary>
    /// Counter of workflow tool invocations routed through the gateway.
    /// </summary>
    private readonly Counter<long> _invocations;

    /// <summary>
    /// Histogram of workflow tool invocation durations routed through the gateway.
    /// </summary>
    private readonly Histogram<double> _duration;

    /// <summary>
    /// Constructor
    /// </summary>
    /// <param name="meterFactory">factory used to create the meter shared by these instruments</param>
    public McpToolMetrics(IMeterFactory meterFactory)
    {
        Meter meter = meterFactory.Create(MeterName);
        _invocations = meter.CreateCounter<long>(
            InvocationsInstrumentName,
            "{invocation}",
            "Workflow tool invocations routed through the MCP gateway"
        );
        _duration = meter.CreateHistogram<double>(
            DurationInstrumentName,
            "s",
            "Duration of workflow tool invocations routed through the MCP gateway",
            advice: new InstrumentAdvice<double>
            {
                HistogramBucketBoundaries = [0.1, 0.5, 1, 5, 10],
            }
        );
    }

    /// <summary>
    /// Records a workflow tool invocation.
    /// </summary>
    /// <param name="toolName">the invoked workflow tool name</param>
    /// <param name="duration">the invocation duration</param>
    /// <param name="isError">whether the invocation failed</param>
    public void RecordToolInvocation(string toolName, TimeSpan duration, bool isError)
    {
        KeyValuePair<string, object?>[] tags = isError
            ? [new(ToolNameTag, toolName), new(ErrorTypeTag, ToolErrorType)]
            : [new(ToolNameTag, toolName)];
        _invocations.Add(1, tags);
        _duration.Record(duration.TotalSeconds, tags);
    }
}
