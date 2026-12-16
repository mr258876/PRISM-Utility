using System.Text;
using PRISM_Utility.Core.Services;
using Xunit;

namespace PrismUtility.Core.Tests;

public sealed class ScanFilmProfileFileServiceTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("prism-profile-");
    private readonly ScanFilmProfileFileService _files = new();
    private string Profile => Path.Combine(_root.FullName, "电影胶片.json");

    [Fact]
    public async Task PathAndPickerStreamsShareUtf8AndReadBomFiles()
    {
        const string text = """{"ProfileName":"电影胶片"}""";
        await _files.WriteJsonAsync(Profile, text);
        Assert.Equal(Encoding.UTF8.GetBytes(text), await File.ReadAllBytesAsync(Profile));
        Assert.Equal(text, await _files.ReadJsonAsync(Profile));
        using var selected = new MemoryStream();
        selected.Write(Encoding.UTF8.GetPreamble());
        selected.Write(Encoding.UTF8.GetBytes(text));
        Assert.Equal(text, await _files.ReadJsonAsync(selected));
        await _files.WriteJsonAsync(selected, "{}");
        Assert.Equal("{}", Encoding.UTF8.GetString(selected.ToArray()));
        Assert.True(selected.CanWrite);
    }

    [Fact]
    public async Task InvalidUtf8IsRejectedWithOrWithoutPreamble()
    {
        foreach (var preamble in new[] { Array.Empty<byte>(), Encoding.UTF8.GetPreamble() })
        {
            using var input = new MemoryStream([.. preamble, 0x7B, 0xC3, 0x28, 0x7D]);
            await Assert.ThrowsAsync<DecoderFallbackException>(() => _files.ReadJsonAsync(input));
        }
    }

    [Fact]
    public async Task ConcurrentPublishersNeverReplaceAnExistingDestination()
    {
        var first = _files.WriteJsonAsync(Profile, """{"id":1}""");
        var second = _files.WriteJsonAsync(Profile, """{"id":2}""");
        await Assert.ThrowsAsync<IOException>(() => Task.WhenAll(first, second));
        Assert.NotEqual(first.IsCompletedSuccessfully, second.IsCompletedSuccessfully);
        var expected = first.IsCompletedSuccessfully ? """{"id":1}""" : """{"id":2}""";
        Assert.Equal(expected, await File.ReadAllTextAsync(Profile));
        await Assert.ThrowsAsync<IOException>(() => _files.WriteJsonAsync(Profile, "{}"));
        Assert.Equal(expected, await File.ReadAllTextAsync(Profile));
        Assert.Equal(Profile, Assert.Single(Directory.GetFiles(_root.FullName)));
    }

    [Fact]
    public async Task LimitCountsUtf8BytesAndProtectsExistingStreamBeforeTruncation()
    {
        const int maximum = ScanFilmProfileEditStateService.MaximumFileBytes;
        var oversized = new string('中', maximum / 3 + 1);
        await Assert.ThrowsAsync<InvalidDataException>(() => _files.WriteJsonAsync(Profile, oversized));
        Assert.False(File.Exists(Profile));
        using var transaction = new MemoryStream("{}"u8.ToArray());
        await Assert.ThrowsAsync<InvalidDataException>(() => _files.WriteJsonAsync(transaction, oversized));
        Assert.Equal("{}", Encoding.UTF8.GetString(transaction.ToArray()));
        await File.WriteAllTextAsync(Profile, oversized);
        await Assert.ThrowsAsync<InvalidDataException>(() => _files.ReadJsonAsync(Profile));
    }

    [Fact]
    public async Task MaximumSizedContentIsAccepted()
    {
        var text = new string('a', ScanFilmProfileEditStateService.MaximumFileBytes);
        await _files.WriteJsonAsync(Profile, text);
        Assert.Equal(text, await _files.ReadJsonAsync(Profile));
    }

    [Fact]
    public async Task CancellationLeavesNoTemporaryOrFinalFile()
    {
        var ct = new CancellationToken(canceled: true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _files.ReadJsonAsync(Profile, ct));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _files.WriteJsonAsync(Profile, "{}", ct));
        Assert.Empty(Directory.GetFiles(_root.FullName));
    }

    public void Dispose() => _root.Delete(recursive: true);
}
