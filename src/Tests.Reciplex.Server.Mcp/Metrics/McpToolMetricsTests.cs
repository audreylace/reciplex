using System.ComponentModel;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Mcp.Authorization;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Errors;
using Reciplex.Server.Mcp.Metrics;
using Reciplex.Server.Mcp.Tools;
using static Tests.Reciplex.Server.Mcp.Tools.McpToolTestHelper;

namespace Tests.Reciplex.Server.Mcp.Metrics;

public sealed class McpToolMetricsTests
{
    private const string SuccessToolName = "metrics_success_target";
    private const string ErrorToolName = "metrics_error_target";

    [Fact]
    public async Task InvokeToolAsync_PermittedTarget_RecordsTargetToolMetrics()
    {
        List<MetricMeasurement> measurements = [];
        using MeterListener listener = StartListener(measurements);
        await using McpTestHost host = await StartMetricsHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        await InvokeTargetAsync(client, SuccessToolName, new Dictionary<string, object?>());
        MetricMeasurement[] recorded = Snapshot(measurements);

        MetricMeasurement invocation = Assert.Single(
            recorded,
            measurement =>
                measurement.InstrumentName == McpToolMetrics.InvocationsInstrumentName
                && MeasurementSucceededFor(measurement, SuccessToolName)
        );
        Assert.Equal(1, invocation.Value);
        Assert.Equal(false, invocation.Tags[McpToolMetrics.IsErrorTag]);
        MetricMeasurement duration = Assert.Single(
            recorded,
            measurement =>
                measurement.InstrumentName == McpToolMetrics.DurationInstrumentName
                && MeasurementSucceededFor(measurement, SuccessToolName)
        );
        Assert.True(duration.Value >= 0);
    }

    [Fact]
    public async Task InvokeToolAsync_ErrorTarget_RecordsToolErrorMetric()
    {
        List<MetricMeasurement> measurements = [];
        using MeterListener listener = StartListener(measurements);
        await using McpTestHost host = await StartMetricsHostAsync();
        await using McpTestClient client = await host.ConnectAsync();

        CallToolResult result = await InvokeTargetAsync(
            client,
            ErrorToolName,
            new Dictionary<string, object?>()
        );

        AssertError(result, McpToolException.NotFoundCode);
        MetricMeasurement[] recorded = Snapshot(measurements);
        MetricMeasurement invocation = Assert.Single(
            recorded,
            measurement =>
                measurement.InstrumentName == McpToolMetrics.InvocationsInstrumentName
                && MeasurementSucceededFor(measurement, ErrorToolName)
        );
        Assert.Equal(true, invocation.Tags[McpToolMetrics.IsErrorTag]);
        MetricMeasurement duration = Assert.Single(
            recorded,
            measurement =>
                measurement.InstrumentName == McpToolMetrics.DurationInstrumentName
                && MeasurementSucceededFor(measurement, ErrorToolName)
        );
        Assert.Equal(true, duration.Tags[McpToolMetrics.IsErrorTag]);
    }

    private static Task<McpTestHost> StartMetricsHostAsync() =>
        McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            configureMcp: mcp => mcp.WithTools<McpToolMetricsTestTools>()
        );

    private static MetricMeasurement[] Snapshot(List<MetricMeasurement> measurements)
    {
        lock (measurements)
        {
            return [.. measurements];
        }
    }

    private static bool MeasurementSucceededFor(MetricMeasurement measurement, string toolName) =>
        measurement.Tags.TryGetValue(McpToolMetrics.ToolNameTag, out object? value)
        && string.Equals(value as string, toolName, StringComparison.Ordinal);

    private static MeterListener StartListener(List<MetricMeasurement> measurements)
    {
        MeterListener listener = new();
        listener.InstrumentPublished = (instrument, activeListener) =>
        {
            if (
                instrument.Meter.Name == McpToolMetrics.MeterName
                && instrument.Name
                    is McpToolMetrics.InvocationsInstrumentName
                        or McpToolMetrics.DurationInstrumentName
            )
            {
                activeListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>(
            (instrument, value, tags, _) => AddMeasurement(measurements, instrument, value, tags)
        );
        listener.SetMeasurementEventCallback<double>(
            (instrument, value, tags, _) => AddMeasurement(measurements, instrument, value, tags)
        );
        listener.Start();
        return listener;
    }

    private static void AddMeasurement(
        List<MetricMeasurement> measurements,
        Instrument instrument,
        double value,
        ReadOnlySpan<KeyValuePair<string, object?>> tags
    )
    {
        Dictionary<string, object?> copiedTags = [];
        foreach (KeyValuePair<string, object?> tag in tags)
        {
            copiedTags[tag.Key] = tag.Value;
        }

        if (
            !copiedTags.TryGetValue(McpToolMetrics.ToolNameTag, out object? toolName)
            || toolName is not string name
            || (name != SuccessToolName && name != ErrorToolName)
        )
        {
            return;
        }

        lock (measurements)
        {
            measurements.Add(new MetricMeasurement(instrument.Name, value, copiedTags));
        }
    }

    private sealed record MetricMeasurement(
        string InstrumentName,
        double Value,
        IReadOnlyDictionary<string, object?> Tags
    );
}

[McpServerToolType]
internal sealed class McpToolMetricsTestTools
{
    [McpServerTool(Name = "metrics_success_target", UseStructuredContent = true)]
    [RequireMcpScope(Scopes.BooksRead)]
    [McpToolCategory(Category = McpToolCategories.Books)]
    [Description("Metrics success target.")]
    public static EchoResult MetricsSuccessTarget() => new("ok");

    [McpServerTool(Name = "metrics_error_target", UseStructuredContent = true)]
    [RequireMcpScope(Scopes.BooksRead)]
    [McpToolCategory(Category = McpToolCategories.Books)]
    [Description("Metrics error target.")]
    public static string MetricsErrorTarget() =>
        throw new McpToolException("not_found", "Missing.");
}
