using LGSTrayPrimitives.MessageStructs;
using MessagePack;
using System.Buffers.Binary;
using System.IO.Pipes;

namespace LGSTrayPrimitives.IPC;

/// <summary>
/// One way named pipe from the HID daemon to the UI. Each message is prefixed with its length.
/// </summary>
/// <remarks>
/// Replaces MessagePipe.Interprocess, which drops messages if more than one arrives per read.
/// </remarks>
public static class DevicePipe
{
    private const int HEADER_LENGTH = sizeof(int);
    private const int MAX_MESSAGE_LENGTH = 64 * 1024;

    private const PipeOptions PIPE_OPTIONS = PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly;

    // Pid of the UI, so that daemons of other instances do not interfere
    private static string GetPipeName(int uiProcessId) => $"LGSTray-{uiProcessId}";

    public static async Task RunServerAsync(int uiProcessId, Action<IPCMessage> onMessage, CancellationToken cancellationToken)
    {
        while (true)
        {
            using var pipe = new NamedPipeServerStream(
                GetPipeName(uiProcessId), PipeDirection.In, 1, PipeTransmissionMode.Byte, PIPE_OPTIONS
            );
            await pipe.WaitForConnectionAsync(cancellationToken);

            try
            {
                while (true)
                {
                    onMessage(await ReadAsync(pipe, cancellationToken));
                }
            }
            catch (Exception e) when (e is IOException or InvalidDataException or MessagePackSerializationException)
            {
                // Daemon was closed or sent something unexpected, wait for the next connection
            }
        }
    }

    public static async Task<Stream> ConnectAsync(int uiProcessId, CancellationToken cancellationToken)
    {
        var pipe = new NamedPipeClientStream(".", GetPipeName(uiProcessId), PipeDirection.Out, PIPE_OPTIONS);
        try
        {
            await pipe.ConnectAsync(cancellationToken);
            return pipe;
        }
        catch
        {
            pipe.Dispose();
            throw;
        }
    }

    public static async Task WriteAsync(Stream pipe, IPCMessage message, CancellationToken cancellationToken)
    {
        byte[] payload = MessagePackSerializer.Serialize(message, cancellationToken: cancellationToken);
        byte[] buffer = new byte[HEADER_LENGTH + payload.Length];
        BinaryPrimitives.WriteInt32LittleEndian(buffer, payload.Length);
        payload.CopyTo(buffer, HEADER_LENGTH);

        await pipe.WriteAsync(buffer, cancellationToken);
    }

    private static async Task<IPCMessage> ReadAsync(Stream pipe, CancellationToken cancellationToken)
    {
        byte[] header = new byte[HEADER_LENGTH];
        await pipe.ReadExactlyAsync(header, cancellationToken);

        int length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is <= 0 or > MAX_MESSAGE_LENGTH)
        {
            throw new InvalidDataException($"Invalid message length {length}");
        }

        byte[] payload = new byte[length];
        await pipe.ReadExactlyAsync(payload, cancellationToken);

        return MessagePackSerializer.Deserialize<IPCMessage?>(payload, cancellationToken: cancellationToken)
            ?? throw new InvalidDataException("Empty message");
    }
}
