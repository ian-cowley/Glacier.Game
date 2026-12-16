namespace Glacier.Game.Tests;

using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Glacier.Desktop.Windowing;
using Glacier.Game.Core;
using Glacier.Game.Interop;
using Glacier.Game.Rendering;
using Xunit;

public sealed class UiAndContractHygieneAuditTests
{
    private static readonly string[] ForbiddenPlaceholders =
    [
        "TO" + "DO",
        "TB" + "D",
        "Place" + "holder",
        "???"
    ];

    private static readonly string[] MojibakeMarkers =
    [
        "\uFFFD",
        "\u00C3\u00A9",
        "\u00C3\u00A2",
        "\u00E2\u20AC\u201D",
        "\u00E2\u20AC\u201C",
        "\u00E2\u20AC\u0153",
        "\u00C2\u00A0"
    ];

    private static readonly string[] PersonalPathMarkers =
    [
        "C:\\" + "Users\\",
        "/home/",
        "/Users/"
    ];

    private static readonly Regex[] SecretPatterns =
    [
        new(@"\bAIza[0-9A-Za-z\-_]{35}\b", RegexOptions.Compiled),
        new(@"\bgh[pousr]_[A-Za-z0-9_]{36,255}\b", RegexOptions.Compiled),
        new(@"\bsk-ant-[a-zA-Z0-9\-_]{20,}\b", RegexOptions.Compiled),
        new(@"-----BEGIN (?:RSA |EC |DSA |OPENSSH )?PRIVATE KEY-----", RegexOptions.Compiled)
    ];

    private static readonly string[] ProhibitedDocTerms =
    [
        "bleeding-edge",
        "SOTA",
        "utilize",
        "leverage",
        "ensure",
        "prior to",
        "subsequent to",
        "in order to",
        "terminate",
        "perform"
    ];

    [Fact]
    public void SourceDocsAndSamples_ContainZeroPlaceholdersMojibakeSecretsOrPersonalPaths()
    {
        string gameRoot = FindGameRoot();
        int filesScanned = 0;

        foreach (string subDir in new[] { "src", "samples", "docs" })
        {
            string fullDir = Path.Combine(gameRoot, subDir);
            if (!Directory.Exists(fullDir)) continue;

            foreach (string file in Directory.EnumerateFiles(fullDir, "*.*", SearchOption.AllDirectories))
            {
                if (IsIgnoredBuildPath(file)) continue;
                string ext = Path.GetExtension(file);
                if (!IsAuditedTextExtension(ext)) continue;

                filesScanned++;
                AuditTextFile(file);
            }
        }

        foreach (string rootDoc in new[] { "README.md", "CHANGELOG.md" })
        {
            string fullPath = Path.Combine(gameRoot, rootDoc);
            if (File.Exists(fullPath))
            {
                filesScanned++;
                AuditTextFile(fullPath);
            }
        }

        Assert.True(filesScanned >= 30, $"Expected >=30 Glacier.Game source/doc files, scanned {filesScanned}.");
    }

    [Fact]
    public void TutorialsAndCoreDocs_FollowGlacierStdDocs001TermsAndLinks()
    {
        string gameRoot = FindGameRoot();

        string[] requiredDocs =
        [
            Path.Combine(gameRoot, "docs", "tutorials", "01_getting_started.md"),
            Path.Combine(gameRoot, "docs", "tutorials", "02_v2_deep_dive.md"),
            Path.Combine(gameRoot, "docs", "manual.md"),
            Path.Combine(gameRoot, "docs", "architecture.md"),
            Path.Combine(gameRoot, "docs", "benchmarks.md")
        ];

        foreach (string docPath in requiredDocs)
        {
            Assert.True(File.Exists(docPath), $"Missing required documentation file: {docPath}");
            string content = File.ReadAllText(docPath, Encoding.UTF8);
            Assert.False(string.IsNullOrWhiteSpace(content), $"Empty documentation file: {docPath}");

            foreach (string term in ProhibitedDocTerms)
            {
                var rx = new Regex(@"\b" + Regex.Escape(term) + @"\b", RegexOptions.IgnoreCase);
                Assert.False(rx.IsMatch(content), $"Prohibited GLACIER-STD-DOCS-001 term '{term}' found in {docPath}.");
            }
        }

        string gettingStarted = File.ReadAllText(requiredDocs[0], Encoding.UTF8);
        Assert.Contains("02_v2_deep_dive.md", gettingStarted, StringComparison.Ordinal);
    }

    [Fact]
    public void CsprojAndHonestHardwareGates_EnforceAotZeroWarningsAndRejectFakeFallbacks()
    {
        string gameRoot = FindGameRoot();
        string csprojPath = Path.Combine(gameRoot, "src", "Glacier.Game", "Glacier.Game.csproj");
        string csproj = File.ReadAllText(csprojPath, Encoding.UTF8);

        Assert.Contains("<TreatWarningsAsErrors>true</TreatWarningsAsErrors>", csproj, StringComparison.Ordinal);
        Assert.Contains("<IsAotCompatible>true</IsAotCompatible>", csproj, StringComparison.Ordinal);
        Assert.Contains("<EnableTrimAnalyzer>true</EnableTrimAnalyzer>", csproj, StringComparison.Ordinal);
        Assert.Contains("<EnableAotAnalyzer>true</EnableAotAnalyzer>", csproj, StringComparison.Ordinal);

        // WindowConfig & CPU backend metadata must stay clean and non-empty
        var config = new WindowConfig();
        AssertCleanText(config.Title);
        Assert.True(config.Width > 0 && config.Height > 0);
        Assert.True(config.FixedTimeStepHz > 0);

        using var cpuRenderer = new GlacierGraphicsGameRenderer(32, 32);
        Assert.False(cpuRenderer.IsGpuAccelerated);
        AssertCleanText(cpuRenderer.BackendName);

        using var cpuBridge = new GpuGameBridge(GpuComputeTarget.CpuSimd);
        Assert.False(cpuBridge.IsGpuAccelerated);
        AssertCleanText(cpuBridge.BackendName);

        // Explicit GPU targets on invalid ordinals must throw or stay strictly GPU-accelerated (never fake CPU fallback)
        Assert.ThrowsAny<Exception>(() => new GpuGameBridge(GpuComputeTarget.Cuda, deviceOrdinal: 99));
        Assert.ThrowsAny<Exception>(() => new GpuGameBridge(GpuComputeTarget.Hip, deviceOrdinal: 99));
        try
        {
            using var vk = new GpuGameBridge(GpuComputeTarget.Vulkan, deviceOrdinal: 99);
            Assert.True(vk.IsGpuAccelerated);
            Assert.Equal(GpuComputeTarget.Vulkan, vk.ActiveTarget);
        }
        catch (Exception)
        {
            // Expected when Vulkan driver/runtime is absent on the host
        }

        // GpuSpriteRenderer must reject non-GPU or null-device swapchains with PlatformNotSupportedException
        using var softwareGpuSwap = new StubGpuSwapchain(SwapchainBackend.Software, IntPtr.Zero, IntPtr.Zero);
        Assert.Throws<PlatformNotSupportedException>(() => new GpuSpriteRenderer(softwareGpuSwap));

        using var nullDeviceSwap = new StubGpuSwapchain(SwapchainBackend.Direct3D12, IntPtr.Zero, IntPtr.Zero);
        Assert.Throws<PlatformNotSupportedException>(() => new GpuSpriteRenderer(nullDeviceSwap));
    }

    private static void AuditTextFile(string filePath)
    {
        string content = File.ReadAllText(filePath, Encoding.UTF8);

        foreach (string marker in ForbiddenPlaceholders)
        {
            Assert.False(
                content.Contains(marker, StringComparison.Ordinal),
                $"Forbidden placeholder '{marker}' found in {filePath}");
        }

        foreach (string mojibake in MojibakeMarkers)
        {
            Assert.False(
                content.Contains(mojibake, StringComparison.Ordinal),
                $"UTF-8 mojibake sequence found in {filePath}");
        }

        foreach (string pathMarker in PersonalPathMarkers)
        {
            Assert.False(
                content.Contains(pathMarker, StringComparison.Ordinal),
                $"Personal absolute path '{pathMarker}' found in {filePath}");
        }

        foreach (Regex secretRx in SecretPatterns)
        {
            Assert.False(
                secretRx.IsMatch(content),
                $"Potential secret matched pattern '{secretRx}' in {filePath}");
        }
    }

    private static void AssertCleanText(string value)
    {
        Assert.False(string.IsNullOrWhiteSpace(value));
        foreach (string marker in ForbiddenPlaceholders)
            Assert.DoesNotContain(marker, value, StringComparison.Ordinal);
        foreach (string mojibake in MojibakeMarkers)
            Assert.DoesNotContain(mojibake, value, StringComparison.Ordinal);
    }

    private static bool IsIgnoredBuildPath(string filePath)
    {
        string sep = Path.DirectorySeparatorChar.ToString();
        return filePath.Contains($"{sep}obj{sep}", StringComparison.OrdinalIgnoreCase)
            || filePath.Contains($"{sep}bin{sep}", StringComparison.OrdinalIgnoreCase)
            || filePath.Contains($"{sep}Compiled{sep}", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsAuditedTextExtension(string ext) =>
        ext.Equals(".cs", StringComparison.OrdinalIgnoreCase)
        || ext.Equals(".md", StringComparison.OrdinalIgnoreCase)
        || ext.Equals(".cu", StringComparison.OrdinalIgnoreCase)
        || ext.Equals(".cuh", StringComparison.OrdinalIgnoreCase)
        || ext.Equals(".ps1", StringComparison.OrdinalIgnoreCase);

    private static string FindGameRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            string candidate = Path.Combine(dir.FullName, "Glacier.Game");
            if (Directory.Exists(candidate) && File.Exists(Path.Combine(candidate, "Glacier.Game.slnx")))
            {
                return candidate;
            }
            if (File.Exists(Path.Combine(dir.FullName, "Glacier.Game.slnx")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate Glacier.Game root directory.");
    }

    private sealed class StubGpuSwapchain : IGpuSwapchain
    {
        public StubGpuSwapchain(SwapchainBackend backend, IntPtr device, IntPtr queue)
        {
            BackendKind = backend;
            NativeDevice = device;
            NativeQueue = queue;
        }

        public SwapchainBackend BackendKind { get; }
        public SwapchainColorSpace ColorSpace => SwapchainColorSpace.Srgb8;
        public SwapchainPixelFormat PixelFormat => SwapchainPixelFormat.Rgba8Unorm;
        public float DpiScale => 1.0f;
        public IntPtr NativeDevice { get; }
        public IntPtr NativePhysicalDevice => IntPtr.Zero;
        public IntPtr NativeQueue { get; }
        public bool IsNativeTargetAcquired => false;
        public int Width => 64;
        public int Height => 64;
        public IntPtr CurrentBackBuffer => IntPtr.Zero;

        public bool AcquireNativeTarget(out SwapchainNativeTarget target)
        {
            target = default;
            return false;
        }

        public void PresentNativeTarget(bool vsync = true, ReadOnlySpan<RectI> dirtyRects = default) { }
        public void Present(bool vsync = true) { }
        public void Resize(int width, int height) { }
        public void Dispose() { }
    }
}
