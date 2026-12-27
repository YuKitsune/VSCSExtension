using System.Text.Json;
using Shouldly;
using VSCSExtension.Core.Messaging;
using VSCSExtension.Core.Remote;
using VSCSExtension.Core.Remote.Messages;

namespace VSCSExtension.Tests;

public class UiPreferenceStoreTests
{
    static UiPreferences Parse(string json) => JsonSerializer.Deserialize<UiPreferences>(json)!;

    [Fact]
    public void ThePreferences_AreTheSavedOnes()
    {
        var store = new FakeSettingsProvider<UiPreferences>(Parse("""{"radioKeys":"full"}"""));

        var preferences = new UiPreferenceStore(store, new ImmediateMessageBus());

        preferences.GetPreferences().Values["radioKeys"].GetString().ShouldBe("full");
    }

    [Fact]
    public void UpdatingThePreferences_ReplacesThem_SavesThem_AndPublishesThem()
    {
        var bus = new ImmediateMessageBus();
        var store = new FakeSettingsProvider<UiPreferences>(Parse("""{"old":true}"""));
        var published = new List<UiPreferences>();
        using var subscription = bus.Subscribe<UiPreferencesChanged>(m => published.Add(m.Preferences));
        var preferences = new UiPreferenceStore(store, bus);

        preferences.UpdatePreferences(Parse("""{"radioKeys":"compact"}"""));

        preferences.GetPreferences().Values.Keys.ShouldBe(["radioKeys"]);
        store.Settings.Values["radioKeys"].GetString().ShouldBe("compact");
        published.Single().Values["radioKeys"].GetString().ShouldBe("compact");
    }

    [Fact]
    public void ThePreferences_AreWrittenAsTheirOwnProperties()
    {
        var json = JsonSerializer.Serialize(Parse("""{"radioKeys":"full"}"""));

        json.ShouldBe("""{"radioKeys":"full"}""");
    }
}
