using Microsoft.Extensions.Options;
using WorkIqAgentBackend.Options;

namespace WorkIqAgentBackend.Services;

public sealed record AgentRuntimeSettings(
    int MaxModelSchemaPayloadBytes,
    int MaxStreamToolPayloadBytes,
    int StreamBufferCapacity);

public interface IAgentRuntimeSettingsStore
{
    AgentRuntimeSettings Current { get; }

    AgentRuntimeSettings ConfiguredDefaults { get; }

    AgentRuntimeSettings Update(AgentRuntimeSettings settings);
}

public sealed class AgentRuntimeSettingsStore : IAgentRuntimeSettingsStore
{
    private AgentRuntimeSettings _current;

    public AgentRuntimeSettingsStore(IOptions<AgentRuntimeSettingsOptions> options)
    {
        ConfiguredDefaults = ToSettings(options.Value);
        Validate(ConfiguredDefaults);
        _current = ConfiguredDefaults;
    }

    public AgentRuntimeSettings Current => Volatile.Read(ref _current);

    public AgentRuntimeSettings ConfiguredDefaults { get; }

    public AgentRuntimeSettings Update(AgentRuntimeSettings settings)
    {
        Validate(settings);
        Interlocked.Exchange(ref _current, settings);
        return settings;
    }

    private static AgentRuntimeSettings ToSettings(AgentRuntimeSettingsOptions options) =>
        new(
            options.MaxModelSchemaPayloadBytes,
            options.MaxStreamToolPayloadBytes,
            options.StreamBufferCapacity);

    private static void Validate(AgentRuntimeSettings settings)
    {
        ValidateRange(
            nameof(settings.MaxModelSchemaPayloadBytes),
            settings.MaxModelSchemaPayloadBytes,
            AgentRuntimeSettingsOptions.MinModelSchemaPayloadBytes,
            AgentRuntimeSettingsOptions.MaxModelSchemaPayloadBytesLimit);
        ValidateRange(
            nameof(settings.MaxStreamToolPayloadBytes),
            settings.MaxStreamToolPayloadBytes,
            AgentRuntimeSettingsOptions.MinStreamToolPayloadBytes,
            AgentRuntimeSettingsOptions.MaxStreamToolPayloadBytesLimit);
        ValidateRange(
            nameof(settings.StreamBufferCapacity),
            settings.StreamBufferCapacity,
            AgentRuntimeSettingsOptions.MinStreamBufferCapacity,
            AgentRuntimeSettingsOptions.MaxStreamBufferCapacity);
    }

    private static void ValidateRange(string name, int value, int minimum, int maximum)
    {
        if (value < minimum || value > maximum)
        {
            throw new AgentRuntimeSettingsValidationException(
                $"{name} must be between {minimum:N0} and {maximum:N0}.");
        }
    }
}

public sealed class AgentRuntimeSettingsValidationException(string message) : Exception(message);