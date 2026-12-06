using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Notifications.Rendering;

namespace Orbit.Modules.Notifications.Tests;

public sealed class LocalizedTemplateStoreTests
{
    [Theory]
    [InlineData("ar-EG", "ar", "dir=\"rtl\" lang=\"ar\"")]
    [InlineData("ar", "ar", "dir=\"rtl\" lang=\"ar\"")]
    [InlineData("en-US", "en", "dir=\"ltr\" lang=\"en\"")]
    [InlineData("fr-FR", "en", "dir=\"ltr\" lang=\"en\"")]
    public async Task ResolveAndRender_VerifyEmail_SupportsArabicRtlAndEnglishFallback(
        string requestedLocale,
        string expectedLocale,
        string expectedDirectionMarkup)
    {
        LocalizedTemplateStore store = new();

        Result<NotificationTemplateDefinition> resolved = await store.ResolveAsync(
            TemplateKeys.VerifyEmail,
            requestedLocale,
            TestContext.Current.CancellationToken);

        Assert.True(resolved.IsSuccess);
        Assert.Equal(expectedLocale, resolved.Value.Locale);

        Dictionary<string, string> tokens = new(StringComparer.Ordinal)
        {
            ["name"] = "<Ahmed & Co>",
            ["verificationUrl"] = "https://orbit.example/verify?t=abc",
        };

        Result<RenderedNotification> rendered = TemplateRenderer.Render(resolved.Value, tokens);

        Assert.True(rendered.IsSuccess);
        Assert.Equal(expectedLocale, rendered.Value.Locale);
        Assert.Contains(expectedDirectionMarkup, rendered.Value.Body, StringComparison.Ordinal);
        Assert.Contains("&lt;Ahmed &amp; Co&gt;", rendered.Value.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("{{name}}", rendered.Value.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("{{verificationUrl}}", rendered.Value.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Resolve_VendorApplicationSubmitted_ExistsInArabicAndEnglish()
    {
        LocalizedTemplateStore store = new();

        Result<NotificationTemplateDefinition> ar = await store.ResolveAsync(
            TemplateKeys.VendorApplicationSubmitted,
            "ar",
            TestContext.Current.CancellationToken);
        Result<NotificationTemplateDefinition> en = await store.ResolveAsync(
            TemplateKeys.VendorApplicationSubmitted,
            "en",
            TestContext.Current.CancellationToken);

        Assert.True(ar.IsSuccess);
        Assert.True(en.IsSuccess);
        Assert.NotEqual(ar.Value.SubjectTemplate, en.Value.SubjectTemplate);
    }

    [Fact]
    public async Task Resolve_UnknownTemplateKey_ReturnsNotFoundError()
    {
        LocalizedTemplateStore store = new();

        Result<NotificationTemplateDefinition> result = await store.ResolveAsync(
            "unknown.template",
            "en",
            TestContext.Current.CancellationToken);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.NotFound, result.Error.Type);
    }
}
