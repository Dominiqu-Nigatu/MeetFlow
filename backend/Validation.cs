using System.Text.RegularExpressions;

namespace MeetFlow.Api;

public static partial class V
{
    public static readonly string[] Statuses = ["todo", "in progress", "done"];
    public const int MaxTranscript = 200_000; //maximum transcript length, 200k characters, about 30k words

//regex for validating email addresses
    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailRx();

//validation methods for all fields below, returning null if valid or an error message if invalid
    public static string? Email(string? e) =>
        string.IsNullOrWhiteSpace(e) ? "Email is required."
        : e.Length > 254 || !EmailRx().IsMatch(e.Trim()) ? "Enter a valid email address." : null;

    public static string? Name(string? n) =>
        string.IsNullOrWhiteSpace(n) ? "Name is required."
        : n.Trim().Length > 100 ? "Name must be 100 characters or fewer." : null;

    public static string? NewPassword(string? p) =>
        string.IsNullOrEmpty(p) ? "Password is required."
        : p.Length < 8 ? "Password must be at least 8 characters."
        : p.Length > 72 ? "Password must be 72 characters or fewer."
        : !p.Any(char.IsLetter) || !p.Any(char.IsDigit) ? "Password must contain a letter and a number." : null;

    public static string? Title(string? t) =>
        string.IsNullOrWhiteSpace(t) ? "Title is required."
        : t.Trim().Length > 200 ? "Title must be 200 characters or fewer." : null;

    public static string? Transcript(string? t) =>
        string.IsNullOrWhiteSpace(t) ? "Transcript is required."
        : t.Length > MaxTranscript ? $"Transcript must be {MaxTranscript:N0} characters or fewer." : null;

    public static string? Date(string? d, bool required = true) =>
        string.IsNullOrWhiteSpace(d) ? (required ? "Date is required." : null)
        : DateOnly.TryParseExact(d, "yyyy-MM-dd", out _) ? null : "Date must look like 2026-12-31.";

    public static string? Status(string? s) =>
        s is null || Statuses.Contains(s) ? null : "Status must be: todo, in progress or done.";

    public static string? Text(string? s, string field, int max, bool required = false) =>
        string.IsNullOrWhiteSpace(s) ? (required ? $"{field} is required." : null)
        : s.Trim().Length > max ? $"{field} must be {max} characters or fewer." : null;

    public static DateOnly? ParseDate(string? d) =>
        DateOnly.TryParseExact(d, "yyyy-MM-dd", out var x) ? x : null;
//returns a bad request result if any of the checks fail, or null if all are valid
    public static IResult? Check(params (string field, string? error)[] checks)
    {
        var errs = checks.Where(c => c.error != null).ToDictionary(c => c.field, c => c.error!);
        return errs.Count == 0 ? null : Results.BadRequest(new { errors = errs });
    }
}

public static class Claims
{
    public static int Uid(System.Security.Claims.ClaimsPrincipal u) => int.Parse(u.FindFirst("sub")!.Value);
}
