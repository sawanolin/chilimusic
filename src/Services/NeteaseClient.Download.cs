using System.Text.Json;
using System.Security.Cryptography;

namespace ChiliMusic;

public sealed partial class NeteaseClient
{
    internal sealed record DownloadInfo(Uri Address, long Size, string Checksum);

    internal static DownloadInfo ParseDownload(JsonElement root, string id, long capacity)
    {
        if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object ||
            Text(data, "id") != RawId(id) || Text(data, "code") != "200" ||
            string.IsNullOrWhiteSpace(Text(data, "url")) ||
            data.TryGetProperty("freeTrialInfo", out var trial) && trial.ValueKind != JsonValueKind.Null)
            throw new ApiException("网易云未授权下载这首歌曲，请检查账号权益、音质或版权状态。");
        if (Text(data, "encodeType").Equals("ncm", StringComparison.OrdinalIgnoreCase)
            || Text(data, "type").ToLowerInvariant() is not ("mp3" or "flac" or "m4a" or "aac" or "wav"))
            throw new ApiException("此下载格式需要使用网易云客户端。");
        long size = (long)Number(data, "size");
        if (size <= 0 || size > capacity) throw new ApiException("下载文件大小无效或超过离线容量。");
        string checksum = Text(data, "md5");
        if (checksum.Length != 32 || !checksum.All(Uri.IsHexDigit)) throw new ApiException("缺少下载校验信息。");
        return new(MediaUri(Text(data, "url")), size, checksum);
    }

    internal async Task DownloadAsync(string id, string quality, string path, long capacity,
        IProgress<(long Bytes, long? Total)>? progress, CancellationToken ct)
    {
        await EnsureAccountAsync(ct);
        var user = UserId;
        string level = quality is "standard" or "higher" or "exhigh" or "lossless" or "hires" ? quality : "exhigh";
        // Playback and download have separate entitlements. Never substitute a streaming URL.
        var root = await RequestAsync("/api/song/enhance/download/url/v1", new()
        {
            ["id"] = RawId(id), ["level"] = level, ["encodeType"] = level is "hires" or "lossless" ? "flac" : "mp3"
        }, ct, eapi: true);
        var info = ParseDownload(root, id, capacity);
        if (!LoggedIn || user != UserId) throw new ApiException("网易云账号已切换，请重新下载。");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        long offset = File.Exists(path) ? new FileInfo(path).Length : 0;
        if (offset >= info.Size) offset = 0;
        using var response = await GetMediaAsync(info.Address, offset > 0 ? $"bytes={offset}-" : null, timeout.Token);
        if (response.StatusCode != System.Net.HttpStatusCode.PartialContent) offset = 0;
        else if (response.Content.Headers.ContentRange?.From != offset || response.Content.Headers.ContentRange?.Length != info.Size)
            throw new ApiException("下载续传位置不一致，请取消后重试。");
        await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
        await WriteDownloadAsync(info, stream, path, offset, progress, timeout);
        if (!LoggedIn || user != UserId) throw new ApiException("网易云账号已切换，请重新下载。");
    }

    internal static async Task WriteDownloadAsync(DownloadInfo info, Stream stream, string path, long offset,
        IProgress<(long Bytes, long? Total)>? progress, CancellationTokenSource timeout)
    {
        var ct = timeout.Token;
        await using (var output = new FileStream(path, offset == 0 ? FileMode.Create : FileMode.Append,
            FileAccess.Write, FileShare.None, 81920, true))
        {
            if (output.Length != offset) throw new ApiException("本地下载进度已变化。");
            byte[] buffer = new byte[81920];
            int n;
            while ((n = await stream.ReadAsync(buffer, ct)) > 0)
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(45));
                if (output.Length + n > info.Size) throw new ApiException("下载文件超过声明长度。");
                await output.WriteAsync(buffer.AsMemory(0,n), ct);
                progress?.Report((output.Length, info.Size));
            }
            if (output.Length != info.Size) throw new ApiException("下载中断，可继续下载。");
        }
        // The service supplies a file checksum for transfer integrity.
        await using var saved = File.OpenRead(path);
        var digest = Convert.ToHexString(await MD5.HashDataAsync(saved, ct));
        if (!info.Checksum.Equals(digest, StringComparison.OrdinalIgnoreCase))
            throw new ApiException("下载校验未通过，请重试。");
    }
}
