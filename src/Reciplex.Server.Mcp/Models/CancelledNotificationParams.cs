using System.Text.Json;
using System.Text.Json.Serialization;

namespace Reciplex.Server.Mcp.Models;

/// <summary>
/// The parameters of a <c>notifications/cancelled</c> notification.
/// </summary>
/// <param name="RequestId">the id of the request being cancelled</param>
/// <param name="Reason">the optional cancellation reason</param>
public sealed record class CancelledNotificationParams(
    [property: JsonPropertyName("requestId")] JsonElement RequestId,
    [property: JsonPropertyName("reason")] JsonElement Reason
);
