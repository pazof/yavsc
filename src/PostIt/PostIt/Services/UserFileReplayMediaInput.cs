using System;
using System.Runtime.InteropServices;
using System.Threading;
using LibVLCSharp.Shared;
using Yavsc.Api.Client;

namespace PostIt.Services;

/// <summary>Authenticated, seekable input backed by a video in My Files.</summary>
public sealed class UserFileReplayMediaInput : MediaInput, IEditorMediaInput
{
    private readonly UserFilesApiClient _api;
    private readonly string _ownerLogin;
    private readonly string _relativePath;
    private readonly long _length;
    private readonly CancellationTokenSource _cancellation = new();
    private byte[] _buffer = [];
    private long _bufferStart;
    private long _position;

    public event Action<string>? Failed;

    public UserFileReplayMediaInput(
        UserFilesApiClient api, string ownerLogin, string relativePath, long length)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
        _ownerLogin = ownerLogin ?? throw new ArgumentNullException(nameof(ownerLogin));
        _relativePath = relativePath ?? throw new ArgumentNullException(nameof(relativePath));
        _length = length;
        CanSeek = true;
    }

    public override bool Open(out ulong size)
    {
        if (_length <= 0)
        {
            size = 0;
            Failed?.Invoke("Le fichier video est vide.");
            return false;
        }
        _position = 0;
        _buffer = [];
        size = (ulong)_length;
        return true;
    }

    public override int Read(IntPtr buffer, uint lengthRequested)
    {
        if (lengthRequested == 0) return 0;
        try
        {
            _cancellation.Token.ThrowIfCancellationRequested();
            if (_position == _length) return 0;
            if (_position < _bufferStart || _position >= _bufferStart + _buffer.Length)
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_cancellation.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(20));
                _buffer = _api.DownloadFileRangeAsync(
                        _ownerLogin, _relativePath,
                        _position, 256 * 1024, _length, timeout.Token)
                    .GetAwaiter().GetResult();
                _bufferStart = _position;
            }
            var offset = checked((int)(_position - _bufferStart));
            var count = (int)Math.Min(lengthRequested, (uint)(_buffer.Length - offset));
            Marshal.Copy(_buffer, offset, buffer, count);
            _position += count;
            return count;
        }
        catch (OperationCanceledException) when (_cancellation.IsCancellationRequested)
        {
            return -1;
        }
        catch (Exception ex)
        {
            Failed?.Invoke($"Lecture du fichier interrompue : {ex.Message}");
            return -1;
        }
    }

    public override bool Seek(ulong offset)
    {
        if (offset > (ulong)_length || _cancellation.IsCancellationRequested) return false;
        _position = (long)offset;
        return true;
    }

    public override void Close() { }

    public void Cancel() => _cancellation.Cancel();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cancellation.Cancel();
            _cancellation.Dispose();
        }
        base.Dispose(disposing);
    }
}
