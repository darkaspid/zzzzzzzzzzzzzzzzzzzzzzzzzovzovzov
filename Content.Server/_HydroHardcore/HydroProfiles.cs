namespace Content.Server._HydroHardcore;

/// <summary>Агропрофиль вида. N/P/K/Micro - множители расхода.</summary>
public sealed record HydroProfile(
    float PhMin = 5.8f, float PhMax = 6.8f,
    float N = 1f, float P = 1f, float K = 1f, float Micro = 1f,
    float LightMin = 0.25f, float LightMax = 4f,
    float HumMin = 40f, float HumMax = 75f,
    float SaltMax = 60f,
    bool Trellis = false, bool Pollination = false, bool Pruning = false, bool NitrogenFixer = false);

public static class HydroProfiles
{
    private static readonly HydroProfile Default = new();

    // Ключ - SeedData.Name, поэтому мутанты и клоны сохраняют профиль вида.
    private static readonly Dictionary<string, HydroProfile> Profiles = new()
    {
        ["seeds-cocoa-name"] = new(5.5f, 6.8f, 1.1f, 1f, 1.4f, LightMax: 1.6f, HumMin: 65, HumMax: 90, SaltMax: 45, Pollination: true, Pruning: true),
        ["seeds-coffee-name"] = new(5.0f, 6.2f, 1.3f, 0.8f, 1.3f, 1.2f, LightMax: 1.8f, HumMin: 55, HumMax: 85, SaltMax: 40, Pollination: true),
        ["seeds-mint-name"] = new(6.0f, 7.0f, 1.3f, 0.7f, 1f, LightMax: 2.5f, HumMin: 50, HumMax: 80, Pruning: true),
        ["seeds-hops-name"] = new(5.7f, 6.8f, 1.5f, 1f, 1.4f, LightMin: 0.6f, HumMin: 40, HumMax: 70, Trellis: true, Pruning: true),
        ["seeds-barley-name"] = new(6.2f, 7.5f, 0.9f, 1f, 0.9f, LightMin: 0.6f, HumMin: 30, HumMax: 60, SaltMax: 80),
        ["seeds-olive-name"] = new(6.5f, 8.0f, 0.7f, 0.6f, 1.2f, 1.3f, LightMin: 0.8f, HumMin: 25, HumMax: 55, SaltMax: 85, Pollination: true, Pruning: true),
        ["seeds-hazelnut-name"] = new(6.0f, 7.0f, 1f, 1f, 1.2f, LightMin: 0.5f, Pollination: true, Pruning: true),
        ["seeds-beans-name"] = new(6.0f, 7.0f, 0.2f, 1.3f, 1f, SaltMax: 35, Trellis: true, NitrogenFixer: true),
        ["seeds-vanilla-name"] = new(6.0f, 7.0f, 0.8f, 0.8f, 0.8f, 1.2f, 0.15f, 1.2f, 70, 90, 35, Trellis: true, Pollination: true),
        ["seeds-cinnamon-name"] = new(4.8f, 6.0f, 1f, 0.7f, 1f, LightMax: 2.5f, HumMin: 65, HumMax: 90, Pruning: true),
        ["seeds-ginger-name"] = new(5.5f, 6.5f, 1f, 0.9f, 1.5f, LightMin: 0.15f, LightMax: 1.4f, HumMin: 60, HumMax: 85, SaltMax: 40),
        ["seeds-cucumber-name"] = new(5.5f, 6.5f, 1.2f, 1f, 1.5f, 1.3f, 0.5f, HumMin: 55, HumMax: 80, SaltMax: 45, Trellis: true, Pollination: true, Pruning: true),
        ["seeds-beet-name"] = new(6.3f, 7.5f, 1f, 1.1f, 1.4f, 1.5f, SaltMax: 80),
        ["seeds-flax-name"] = new(5.8f, 7.0f, 0.6f, 1f, 1f, LightMin: 0.5f, HumMin: 35, HumMax: 65),
        ["seeds-bamboo-name"] = new(5.5f, 6.5f, 1.8f, 0.8f, 1.2f, HumMin: 55, HumMax: 90, Pruning: true),
        ["seeds-hevea-name"] = new(4.5f, 5.8f, 1.2f, 0.9f, 1.3f, LightMin: 0.5f, HumMin: 70, HumMax: 95, SaltMax: 35),
    };

    public static HydroProfile Get(string seedName) => Profiles.GetValueOrDefault(seedName, Default);
}
