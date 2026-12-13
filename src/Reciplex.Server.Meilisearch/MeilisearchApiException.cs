namespace Reciplex.Server.Meilisearch;

/// <summary>
/// Exception thrown when an error is encountered with the search index API
/// </summary>
/// <param name="message">the message describing the error</param>
/// <param name="ex">wrapped exception if there is one</param>
public class MeilisearchApiException(string message, Exception? ex = null)
    : Exception(message, ex) { }
