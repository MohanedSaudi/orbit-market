using System.Net;
using System.Text.RegularExpressions;

using Orbit.BuildingBlocks.Domain;

namespace Orbit.Modules.Notifications.Rendering;

internal sealed record RenderedNotification(string Subject, string Body, string Locale);

internal static partial class TemplateRenderer
{
    public static Result<RenderedNotification> Render(
        NotificationTemplateDefinition template,
        IReadOnlyDictionary<string, string> tokens)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(tokens);

        string subject = PlaceholderRegex().Replace(
            template.SubjectTemplate,
            match => tokens.TryGetValue(match.Groups[1].Value, out string? value) ? value : string.Empty);

        string renderedBody = PlaceholderRegex().Replace(
            template.BodyTemplate,
            match => tokens.TryGetValue(match.Groups[1].Value, out string? value)
                ? WebUtility.HtmlEncode(value)
                : string.Empty);

        string dir = string.Equals(template.Locale, "ar", StringComparison.Ordinal) ? "rtl" : "ltr";
        string wrappedBody = renderedBody.Contains("dir=", StringComparison.OrdinalIgnoreCase)
            ? renderedBody
            : $"<div dir=\"{dir}\" lang=\"{template.Locale}\">{renderedBody}</div>";

        return Result.Success(new RenderedNotification(subject.Trim(), wrappedBody, template.Locale));
    }

    [GeneratedRegex(@"\{\{\s*([a-zA-Z0-9_.-]+)\s*\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex PlaceholderRegex();
}
