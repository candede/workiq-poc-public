using WorkIqAgentBackend.Options;
using WorkIqAgentBackend.Services;
using OptionsFactory = Microsoft.Extensions.Options.Options;

namespace WorkIqAgentBackend.Tests;

public sealed class AgentRuntimeSettingsStoreTests
{
    [Fact]
    public void Constructor_UsesConfiguredDefaults()
    {
        var store = CreateStore(new AgentRuntimeSettingsOptions
        {
            MaxModelSchemaPayloadBytes = 64 * 1024,
            MaxStreamToolPayloadBytes = 24 * 1024,
            StreamBufferCapacity = 48
        });

        Assert.Equal(store.ConfiguredDefaults, store.Current);
        Assert.Equal(64 * 1024, store.Current.MaxModelSchemaPayloadBytes);
        Assert.Equal(24 * 1024, store.Current.MaxStreamToolPayloadBytes);
        Assert.Equal(48, store.Current.StreamBufferCapacity);
    }

    [Fact]
    public void Update_ReplacesCurrentValuesWithoutChangingConfiguredDefaults()
    {
        var store = CreateStore(new AgentRuntimeSettingsOptions());
        var updated = new AgentRuntimeSettings(72 * 1024, 20 * 1024, 40);

        var result = store.Update(updated);

        Assert.Equal(updated, result);
        Assert.Equal(updated, store.Current);
        Assert.NotEqual(updated, store.ConfiguredDefaults);
    }

    [Fact]
    public void Update_RejectsOutOfRangeValuesAndPreservesCurrentValues()
    {
        var store = CreateStore(new AgentRuntimeSettingsOptions());
        var original = store.Current;

        var exception = Assert.Throws<AgentRuntimeSettingsValidationException>(() =>
            store.Update(original with { MaxModelSchemaPayloadBytes = 1 }));

        Assert.Contains(nameof(AgentRuntimeSettings.MaxModelSchemaPayloadBytes), exception.Message);
        Assert.Equal(original, store.Current);
    }

    [Fact]
    public void Constructor_RejectsOutOfRangeConfiguredDefaults()
    {
        var options = new AgentRuntimeSettingsOptions
        {
            StreamBufferCapacity = AgentRuntimeSettingsOptions.MaxStreamBufferCapacity + 1
        };

        var exception = Assert.Throws<AgentRuntimeSettingsValidationException>(() => CreateStore(options));

        Assert.Contains(nameof(AgentRuntimeSettings.StreamBufferCapacity), exception.Message);
    }

    private static AgentRuntimeSettingsStore CreateStore(AgentRuntimeSettingsOptions options) =>
        new(OptionsFactory.Create(options));
}