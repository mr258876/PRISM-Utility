using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using PRISM_Utility.Core.Models;
using PRISM_Utility.Core.Services;
using Xunit;

namespace PrismUtility.Core.Tests;

[Trait("Category", "FilmProfile")]
public sealed class ScanFilmProfileEditStateServiceTests
{
    private readonly ScanFilmProfileEditStateService _service = new();

    [Fact]
    public void RoundTrip_UnnamedConfiguration_PreservesEmptyAndInvalidInputExactly()
    {
        var current = ScanFilmProfileDraft.CreateDefault();
        var file = new ScanFilmProfileEditState(
            current,
            new Dictionary<string, string?>
            {
                ["RowsText"] = string.Empty,
                ["TargetLinePitchText"] = "  invalid value  ",
                ["ProfileNameText"] = null
            },
            new Dictionary<string, IReadOnlyDictionary<string, string?>>
            {
                ["Red"] = new Dictionary<string, string?>
                {
                    ["ExposureMicroseconds"] = "-1.5e?",
                    ["Adc1GainText"] = "  ",
                    ["EffectiveStartText"] = string.Empty
                }
            });

        var parsed = _service.Parse(_service.Serialize(file));

        Assert.True(parsed.CanOpen);
        Assert.Equal(ScanFilmProfileEditStateError.None, parsed.Error);
        var restored = Assert.IsType<ScanFilmProfileEditState>(parsed.EditState);
        Assert.True(current.HasSameContentAs(restored.CurrentDraft));
        Assert.Equal(string.Empty, restored.CurrentDraft.ProfileName);
        Assert.Empty(restored.CurrentDraft.ChannelProfiles);
        Assert.Equal(file.RawFields, restored.RawFields);
        Assert.Equal(file.ChannelRawFields["Red"], restored.ChannelRawFields["red"]);
        Assert.False(new ScanFilmProfileDocumentService().Build(restored.CurrentDraft).CanApply);
    }

    [Fact]
    public void RoundTrip_TypedChannelProfilesArePreservedWithoutNormalization()
    {
        var source = new ScanFilmProfileDocumentService().Parse(ReadFixture("full-v5.json"));
        var baseline = ScanFilmProfileDraft.FromDocument(Assert.IsType<ScanFilmParameterProfileSet>(source.Document)).Draft;
        var current = new ScanFilmProfileDraft(
            "  unfinished name  ",
            baseline.SavedAtUtc,
            baseline.ChannelProfiles,
            baseline.SelectedCalibrationChannel,
            baseline.AcquisitionSettings! with { Rows = 0, TargetLinePitchMicrometers = -3.25 },
            new ScanFilmScanRecipeSettings(
                new ScanChannelAssignment("Red", "Green", "Blue", "White", true, false, true, false),
                ScanColorManagementOptions.CreateDefault() with { OutputGamma = -1 },
                ScanChannelAlignmentMode.EccThenMutualInformation,
                ScanDngExportMode.LinearRgbIrw));

        var restored = Assert.IsType<ScanFilmProfileEditState>(
            _service.Parse(_service.Serialize(new ScanFilmProfileEditState(current))).EditState);

        Assert.True(current.HasSameContentAs(restored.CurrentDraft));
        Assert.Equal("  unfinished name  ", restored.CurrentDraft.ProfileName);
        Assert.Equal(0, restored.CurrentDraft.AcquisitionSettings!.Rows);
        Assert.Equal(-3.25, restored.CurrentDraft.AcquisitionSettings.TargetLinePitchMicrometers);
        Assert.Equal(-1, restored.CurrentDraft.ScanRecipeSettings!.ColorManagement!.OutputGamma);
    }

    [Fact]
    public void Constructor_CopiesRawFieldsAndChannelCollections()
    {
        var fields = new Dictionary<string, string?> { ["RowsText"] = "unfinished" };
        var channelFields = new Dictionary<string, string?> { ["ExposureText"] = string.Empty };
        var channels = new Dictionary<string, IReadOnlyDictionary<string, string?>> { ["Blue"] = channelFields };
        var file = new ScanFilmProfileEditState(ScanFilmProfileDraft.CreateDefault(), fields, channels);

        fields["RowsText"] = "128";
        channelFields["ExposureText"] = "100";
        channels.Clear();

        Assert.Equal("unfinished", file.RawFields["RowsText"]);
        Assert.Equal(string.Empty, file.ChannelRawFields["Blue"]["ExposureText"]);
    }

    [Fact]
    public void IncompleteConfiguration_IsRejectedByRunnableDocumentParser()
    {
        var text = _service.Serialize(EmptyFile());

        var parsed = new ScanFilmProfileDocumentService().Parse(text);

        Assert.False(parsed.CanApply);
        Assert.Null(parsed.Document);
        Assert.Contains(parsed.Validation.Issues, issue => issue.Code == ScanFilmProfileValidationCode.MissingRequiredProperty);
        Assert.Equal(ScanFilmProfileEditStateService.DocumentKind, JObject.Parse(text)["Kind"]!.Value<string>());
        Assert.Null(JObject.Parse(text)["SchemaVersion"]);
    }

    [Fact]
    public void RunnableProfile_IsRejectedAsAnEditState()
    {
        var parsed = _service.Parse(ReadFixture("full-v5.json"));

        Assert.False(parsed.CanOpen);
        Assert.Null(parsed.EditState);
        Assert.Equal(ScanFilmProfileEditStateError.UnsupportedKind, parsed.Error);
    }

    [Theory]
    [InlineData("Kind", "\"some-other-document\"", ScanFilmProfileEditStateError.UnsupportedKind)]
    [InlineData("Version", "2", ScanFilmProfileEditStateError.UnsupportedVersion)]
    [InlineData("Version", "\"1\"", ScanFilmProfileEditStateError.UnsupportedVersion)]
    [InlineData("Version", "1.0", ScanFilmProfileEditStateError.UnsupportedVersion)]
    public void Parse_RejectsDifferentKindOrUnsupportedVersion(string path, string replacement, ScanFilmProfileEditStateError expected)
    {
        var root = JObject.Parse(_service.Serialize(EmptyFile()));
        root.SelectToken(path)!.Replace(JToken.Parse(replacement));

        var parsed = _service.Parse(root.ToString(Formatting.None));

        Assert.False(parsed.CanOpen);
        Assert.Null(parsed.EditState);
        Assert.Equal(expected, parsed.Error);
        Assert.Equal(path, parsed.FieldPath);
    }

    [Theory]
    [InlineData("CurrentDraft", "null")]
    [InlineData("CurrentDraft.ProfileName", "128")]
    [InlineData("CurrentDraft.ProfileName", "null")]
    [InlineData("CurrentDraft.SavedAtUtc", "\"not a timestamp\"")]
    [InlineData("CurrentDraft.ChannelProfiles", "[]")]
    [InlineData("CurrentDraft.ChannelProfiles", "{\"Red\":null}")]
    [InlineData("CurrentDraft.AcquisitionSettings.Rows", "\"128\"")]
    [InlineData("CurrentDraft.AcquisitionSettings.WarmUpEnabled", "\"true\"")]
    [InlineData("CurrentDraft.AcquisitionSettings.Led1Level", "65536")]
    [InlineData("RawFields", "{\"RowsText\":128}")]
    [InlineData("RawFields", "{\"RowsText\":{\"nested\":\"value\"}}")]
    [InlineData("ChannelRawFields", "{\"Blue\":null}")]
    [InlineData("ChannelRawFields", "{\"Blue\":{},\"blue\":{}}")]
    public void Parse_RejectsWrongStorageTypesWithoutProducingPartialState(string path, string replacement)
    {
        var root = JObject.Parse(_service.Serialize(EmptyFile()));
        root.SelectToken(path)!.Replace(JToken.Parse(replacement));

        var parsed = _service.Parse(root.ToString(Formatting.None));

        Assert.False(parsed.CanOpen);
        Assert.Null(parsed.EditState);
        Assert.Equal(ScanFilmProfileEditStateError.InvalidShape, parsed.Error);
    }

    [Theory]
    [InlineData("CurrentDraft")]
    [InlineData("RawFields")]
    [InlineData("ChannelRawFields")]
    public void Parse_RejectsMissingRequiredEnvelopeMember(string member)
    {
        var root = JObject.Parse(_service.Serialize(EmptyFile()));
        root.Remove(member);

        var parsed = _service.Parse(root.ToString(Formatting.None));

        Assert.False(parsed.CanOpen);
        Assert.Equal(ScanFilmProfileEditStateError.InvalidShape, parsed.Error);
    }

    [Fact]
    public void Parse_RejectsUnknownMembersToAvoidSilentlyLosingEditingData()
    {
        var root = JObject.Parse(_service.Serialize(EmptyFile()));
        root["SomeFutureEditorState"] = "unsaved work";

        var parsed = _service.Parse(root.ToString(Formatting.None));

        Assert.False(parsed.CanOpen);
        Assert.Equal(ScanFilmProfileEditStateError.InvalidShape, parsed.Error);
    }

    [Fact]
    public void Parse_RejectsDuplicateMembersAndTrailingDocument()
    {
        var text = _service.Serialize(EmptyFile());
        var duplicated = text.Replace("\"Version\": 1", "\"Version\": 1, \"Version\": 1", StringComparison.Ordinal);

        Assert.Equal(ScanFilmProfileEditStateError.InvalidJson, _service.Parse(duplicated).Error);
        Assert.Equal(ScanFilmProfileEditStateError.InvalidJson, _service.Parse(text + " {}").Error);
        Assert.Equal(ScanFilmProfileEditStateError.InvalidJson, _service.Parse("[1, 2]").Error);
        Assert.Equal(ScanFilmProfileEditStateError.InvalidJson, _service.Parse(null).Error);
    }

    [Fact]
    public void Parse_EnforcesFileSizeInUtf8Bytes()
    {
        var text = new string('中', ScanFilmProfileEditStateService.MaximumFileBytes / 3 + 1);

        var parsed = _service.Parse(text);

        Assert.False(parsed.CanOpen);
        Assert.Equal(ScanFilmProfileEditStateError.TooLarge, parsed.Error);
    }

    [Fact]
    public void Serialize_RejectsExcessiveRawFieldText_WithoutTruncatingIt()
    {
        var file = new ScanFilmProfileEditState(
            ScanFilmProfileDraft.CreateDefault(),
            new Dictionary<string, string?>
            {
                ["RowsText"] = new string('1', ScanFilmProfileEditStateService.MaximumFieldTextLength + 1)
            });

        Assert.Throws<ArgumentException>(() => _service.Serialize(file));
        Assert.Equal(ScanFilmProfileEditStateService.MaximumFieldTextLength + 1, file.RawFields["RowsText"]!.Length);
    }

    [Fact]
    public void Parse_RejectsExcessiveFieldOrChannelCounts()
    {
        var root = JObject.Parse(_service.Serialize(EmptyFile()));
        root["RawFields"] = JObject.FromObject(Enumerable.Range(0, ScanFilmProfileEditStateService.MaximumRawFields + 1)
            .ToDictionary(index => $"field{index}", _ => string.Empty));
        Assert.Equal(ScanFilmProfileEditStateError.InvalidShape, _service.Parse(root.ToString(Formatting.None)).Error);

        root["RawFields"] = new JObject();
        root["ChannelRawFields"] = JObject.FromObject(Enumerable.Range(0, ScanFilmProfileEditStateService.MaximumChannels + 1)
            .ToDictionary(index => $"channel{index}", _ => new Dictionary<string, string?>()));
        Assert.Equal(ScanFilmProfileEditStateError.InvalidShape, _service.Parse(root.ToString(Formatting.None)).Error);
    }

    private static ScanFilmProfileEditState EmptyFile()
        => new(ScanFilmProfileDraft.CreateDefault());

    private static string ReadFixture(string fileName)
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "FilmProfile", fileName));
}
