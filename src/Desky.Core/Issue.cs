namespace Desky.Core;

public enum IssueSeverity { Success, Info, Warning, Error }

/// <summary>A problem or note that is shown to the user. Messages may contain paths, so issues are never logged verbatim: only <see cref="Code"/> is.</summary>
public sealed record Issue(string Code, IssueSeverity Severity, string Message, string? Suggestion = null)
{
    public static Issue Error(string code, string message, string? suggestion = null) => new(code, IssueSeverity.Error, message, suggestion);
    public static Issue Warning(string code, string message, string? suggestion = null) => new(code, IssueSeverity.Warning, message, suggestion);
    public static Issue Success(string code, string message, string? suggestion = null) => new(code, IssueSeverity.Success, message, suggestion);
    public static Issue Info(string code, string message, string? suggestion = null) => new(code, IssueSeverity.Info, message, suggestion);
}
