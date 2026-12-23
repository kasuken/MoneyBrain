using System.Collections;
using System.Globalization;
using System.Net;
using System.Resources;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MoneyBrain.Web.Application.InsightExplorer.Models;
using MoneyBrain.Web.Application.Mcp;
using MoneyBrain.Web.Application.Tips;
using MoneyBrain.Web.Application.Transactions.Filtering;
using MoneyBrain.Web.Domain.Enums;
using MoneyBrain.Web.Resources;
using MoneyBrain.Web.Tests.Infrastructure;

namespace MoneyBrain.Web.Tests;

[TestClass]
public sealed class LocalizationTests
{
    [TestMethod]
    [DataRow("it")]
    [DataRow("es")]
    [DataRow("de")]
    public void Translations_cover_every_neutral_message_and_preserve_format_arguments(string language)
    {
        foreach (var marker in new[] { typeof(SharedResource), typeof(McpResource) })
        {
            var manager = new ResourceManager(marker);
            var neutral = manager.GetResourceSet(CultureInfo.InvariantCulture, true, false);
            var translated = manager.GetResourceSet(CultureInfo.GetCultureInfo(language), true, false);
            Assert.IsNotNull(neutral);
            Assert.IsNotNull(translated);
            foreach (DictionaryEntry entry in neutral)
            {
                var key = (string)entry.Key;
                var original = neutral.GetString(key);
                var localized = translated.GetString(key);
                Assert.IsFalse(string.IsNullOrWhiteSpace(original), key);
                Assert.IsFalse(string.IsNullOrWhiteSpace(localized), $"{language}: {key}");
                CollectionAssert.AreEqual(Arguments(original), Arguments(localized), $"{language}: {key}");
            }
        }
    }

    private static string[] Arguments(string message)
    {
        _ = CompositeFormat.Parse(message);
        return Regex.Matches(message, @"(?<!\{)\{(\d+)").Select(m => m.Groups[1].Value).Distinct().Order().ToArray();
    }

    [TestMethod]
    public void Component_lookups_exist_and_shared_keys_are_unique()
    {
        using var factory = new MoneyBrainFactory(enabled: false);
        var root = factory.Services.GetRequiredService<IWebHostEnvironment>().ContentRootPath;
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "Resources"), "SharedResource*.resx"))
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in XDocument.Load(file).Descendants("data"))
            {
                var key = entry.Attribute("name")?.Value;
                Assert.IsNotNull(key);
                Assert.IsTrue(keys.Add(key), $"Duplicate {key} in {file}");
            }
        }

        var resources = new ResourceManager(typeof(SharedResource)).GetResourceSet(CultureInfo.InvariantCulture, true, false);
        Assert.IsNotNull(resources);
        var files = Directory.EnumerateFiles(Path.Combine(root, "Components"), "*", SearchOption.AllDirectories)
            .Where(file => Path.GetExtension(file) is ".razor" or ".cs");
        foreach (var file in files)
        {
            foreach (Match lookup in Regex.Matches(File.ReadAllText(file), """\b(?:L|localizer)\[\s*"([^"]+)"\s*[,\]]"""))
            {
                var key = lookup.Groups[1].Value;
                Assert.IsNotNull(resources.GetString(key), $"{file}: {key}");
            }
        }

        CheckEnum<AccountType>("AccountType_");
        CheckEnum<AccountSubType>("SubType_");
        CheckEnum<TransactionType>("Trans_Type");
        CheckEnum<TransactionStatus>("Status_");
        CheckEnum<SnapshotType>("SnapshotType_");
        CheckEnum<AggregationFunction>("Insight_Func");

        void CheckEnum<T>(string prefix) where T : struct, Enum
        {
            foreach (var value in Enum.GetNames<T>())
                Assert.IsNotNull(resources.GetString(prefix + value), prefix + value);
        }
    }

    [TestMethod]
    public async Task Switching_language_refreshes_cached_tips_without_changing_their_identity()
    {
        await using var factory = new MoneyBrainFactory(enabled: false);
        await using var scope = factory.Services.CreateAsyncScope();
        var tips = scope.ServiceProvider.GetRequiredService<IEducationalTipService>();
        var original = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            var english = await tips.GetActiveTipsAsync(FinanceDatabase.Owner);
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("it");
            var italian = await tips.GetActiveTipsAsync(FinanceDatabase.Owner);
            Assert.IsNotEmpty(english);
            CollectionAssert.AreEquivalent(english.Select(t => t.Id).ToArray(), italian.Select(t => t.Id).ToArray());
            foreach (var tip in english)
            {
                var translated = italian.Single(t => t.Id == tip.Id);
                Assert.AreNotEqual(tip.Title, translated.Title);
                Assert.AreNotEqual(tip.Description, translated.Description);
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = original;
        }
    }

    [TestMethod]
    public async Task Localized_redirect_errors_are_not_styled_as_success()
    {
        await using var factory = new MoneyBrainFactory(enabled: false);
        using var client = factory.CreateHttpsClient();
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("de");
        using var response = await client.GetAsync("/Account/ConfirmEmailChange");
        Assert.AreEqual(HttpStatusCode.Found, response.StatusCode);
        Assert.IsNotNull(response.Headers.Location);
        var html = WebUtility.HtmlDecode(await client.GetStringAsync(response.Headers.Location));
        var message = new ResourceManager(typeof(SharedResource)).GetString(
            "Auth_ConfirmEmailChange_InvalidLink", CultureInfo.GetCultureInfo("de"));
        Assert.IsNotNull(message);
        StringAssert.Matches(html, new Regex($"""alert-danger"[^>]*>\s*{Regex.Escape(message)}"""));
    }

    [TestMethod]
    [DataRow("en")]
    [DataRow("de")]
    [DataRow("it")]
    [DataRow("es")]
    public async Task Registration_shows_localized_validation_and_password_policy_errors(string language)
    {
        await using var factory = new MoneyBrainFactory(enabled: false);
        using var client = factory.CreateHttpsClient();
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd(language);
        var culture = CultureInfo.GetCultureInfo(language);
        var manager = new ResourceManager(typeof(SharedResource));
        string Text(string key) => manager.GetString(key, culture) ?? throw new AssertFailedException(key);
        const string path = "/Account/Register";
        var form = OAuthFlow.HiddenFields(await client.GetStringAsync(path));
        form["_handler"] = "register";
        form["Input.Email"] = "invalid";
        form["Input.Password"] = "short";
        form["Input.ConfirmPassword"] = "different";
        using var invalid = await client.PostAsync(path, new FormUrlEncodedContent(form));
        var html = WebUtility.HtmlDecode(await invalid.EnsureSuccessStatusCode().Content.ReadAsStringAsync());
        StringAssert.Contains(html, Text("Msg_InvalidEmail"));
        StringAssert.Contains(html, Text("Validation_PasswordMismatch"));
        StringAssert.Contains(html, string.Format(culture, Text("Validation_PasswordLength"), "", 100, 6));

        form["Input.Email"] = "example@example.test";
        form["Input.Password"] = form["Input.ConfirmPassword"] = "lowercase";
        using var weak = await client.PostAsync(path, new FormUrlEncodedContent(form));
        html = WebUtility.HtmlDecode(await weak.EnsureSuccessStatusCode().Content.ReadAsStringAsync());
        StringAssert.Contains(html, "alert-danger");
        StringAssert.Contains(html, Text("Auth_PasswordDigit"));
    }
}
