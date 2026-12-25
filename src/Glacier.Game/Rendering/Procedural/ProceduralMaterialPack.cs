namespace Glacier.Game.Rendering.Procedural;

using System;
using Glacier.Game.Rendering;

/// <summary>
/// Ready-to-use procedural PBR material archetypes combining Gray-Scott reaction-diffusion,
/// Chladni acoustic eigenmodes, EINSTEIN-SIREN sinusoidal neural fields, and Growing-NCA-inspired
/// self-healing regeneration.
/// </summary>
public enum ProceduralMaterialPreset
{
    CausticOcean = 0,
    LivingCoral = 1,
    WeatheredHull = 2,
    CrystallineMetal = 3,
    SelfHealingArmor = 4
}

/// <summary>
/// Disposable material bundle holding synthesized tileable PBR textures and, for
/// <see cref="ProceduralMaterialPreset.SelfHealingArmor"/>, an interactive <see cref="SelfHealingField"/>.
/// </summary>
public sealed class ProceduralMaterialInstance : IDisposable
{
    private bool _disposed;

    public ProceduralMaterialPreset Preset { get; }
    public ProceduralPbrTextureSet Textures { get; }
    public PbrMaterialPalette Palette { get; }
    public float DefaultRoughness { get; }
    public SelfHealingField? HealingField { get; }

    public ProceduralMaterialInstance(
        ProceduralMaterialPreset preset,
        ProceduralPbrTextureSet textures,
        in PbrMaterialPalette palette,
        SelfHealingField? healingField = null)
    {
        ArgumentNullException.ThrowIfNull(textures);
        Preset = preset;
        Textures = textures;
        Palette = palette;
        DefaultRoughness = Math.Clamp((palette.LowRoughness + palette.HighRoughness) * 0.5f, 0.04f, 1f);
        HealingField = healingField;
    }

    /// <summary>
    /// Creates a <see cref="MaterialPbr"/> wired to an already uploaded albedo texture ID.
    /// </summary>
    public MaterialPbr CreateMaterial(int albedoTextureId, float ambient = 0.12f)
        => Textures.ToMaterialPbr(albedoTextureId, DefaultRoughness, ambient);

    /// <summary>
    /// Uploads the albedo texture to <paramref name="renderer"/> and outputs a ready-to-bind <see cref="MaterialPbr"/>.
    /// Caller remains responsible for calling <see cref="ITexturedRenderer.DestroyTexture"/> when unloading.
    /// </summary>
    public int UploadAndCreateMaterial(ITexturedRenderer renderer, out MaterialPbr material, float ambient = 0.12f)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int texId = Textures.UploadAlbedo(renderer);
        material = CreateMaterial(texId, ambient);
        return texId;
    }

    /// <summary>
    /// Advances the attached <see cref="HealingField"/> (if present) and refreshes the CPU texture maps.
    /// Returns <c>false</c> if this material has no healing field.
    /// </summary>
    public bool StepSelfHealing(int iterations, out ProceduralPbrTextureSet? updatedTextures)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (HealingField is null)
        {
            updatedTextures = null;
            return false;
        }

        HealingField.Step(iterations);
        var palette = Palette;
        updatedTextures = HealingField.BakePbrTextures(in palette);
        return true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Textures.Dispose();
    }
}

/// <summary>
/// One-call factory for ready-to-render procedural science PBR materials wired directly
/// to <see cref="Texture2D"/> and <see cref="MaterialPbr"/>.
/// </summary>
public static class ProceduralMaterialPack
{
    public static PbrMaterialPalette GetDefaultPalette(ProceduralMaterialPreset preset) => preset switch
    {
        ProceduralMaterialPreset.CausticOcean     => SirenNeuralField.GetPresetPalette(SirenFieldPreset.WaterCaustics),
        ProceduralMaterialPreset.LivingCoral      => GrayScottTuringGenerator.GetPresetPalette(GrayScottPreset.Coral),
        ProceduralMaterialPreset.WeatheredHull    => GrayScottTuringGenerator.GetPresetPalette(GrayScottPreset.RustWeathering),
        ProceduralMaterialPreset.CrystallineMetal => ChladniModalGenerator.GetPresetPalette(ChladniPreset.StarburstMandala),
        ProceduralMaterialPreset.SelfHealingArmor => new(
            LowColor: new Color32(28, 36, 48, 255),
            MidColor: new Color32(84, 118, 146, 255),
            HighColor: new Color32(142, 232, 224, 255),
            LowRoughness: 0.44f,
            HighRoughness: 0.16f,
            Metallic: 0.82f,
            NormalStrength: 3.0f),
        _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, "Unknown procedural material preset.")
    };

    /// <summary>
    /// Synthesizes a complete tileable procedural PBR material instance for the requested archetype.
    /// </summary>
    public static ProceduralMaterialInstance Create(ProceduralMaterialPreset preset, int size = 128, ulong seed = 42)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 8);
        var palette = GetDefaultPalette(preset);

        return preset switch
        {
            ProceduralMaterialPreset.CausticOcean => new ProceduralMaterialInstance(
                preset,
                SirenNeuralField.GeneratePreset(SirenFieldPreset.WaterCaustics, size: size, timePhase: 0f, seed: seed),
                in palette),

            ProceduralMaterialPreset.LivingCoral => new ProceduralMaterialInstance(
                preset,
                GrayScottTuringGenerator.GeneratePreset(GrayScottPreset.Coral, size: size, steps: 900, seed: seed),
                in palette),

            ProceduralMaterialPreset.WeatheredHull => new ProceduralMaterialInstance(
                preset,
                GrayScottTuringGenerator.GeneratePreset(GrayScottPreset.RustWeathering, size: size, steps: 900, seed: seed),
                in palette),

            ProceduralMaterialPreset.CrystallineMetal => new ProceduralMaterialInstance(
                preset,
                ChladniModalGenerator.GeneratePreset(ChladniPreset.StarburstMandala, size: size),
                in palette),

            ProceduralMaterialPreset.SelfHealingArmor => CreateSelfHealingArmor(size: size, seed: seed),

            _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, "Unknown procedural material preset.")
        };
    }

    /// <summary>
    /// Synthesizes a metallic Chladni-plated armor material paired with a periodic <see cref="SelfHealingField"/>.
    /// </summary>
    public static ProceduralMaterialInstance CreateSelfHealingArmor(
        int size = 128,
        ulong seed = 42,
        float healRate = 0.24f,
        float fireRate = 0.75f)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 8);
        var palette = GetDefaultPalette(ProceduralMaterialPreset.SelfHealingArmor);
        var chladni = ChladniModalGenerator.GetPresetParameters(ChladniPreset.Labyrinth);
        var textures = ChladniModalGenerator.Generate(size, size, in chladni, in palette);
        var healing = new SelfHealingField(size, size, textures.HeightField, healRate: healRate, fireRate: fireRate, aliveThreshold: 0.1f, seed: seed);
        return new ProceduralMaterialInstance(ProceduralMaterialPreset.SelfHealingArmor, textures, in palette, healing);
    }
}
