using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace TestGame;

internal sealed partial class PublishedFields
{
    private const int PublicationSize = 16;
    private Guid? coinPublication = Guid.NewGuid();

    internal void SetCoinsPublished(bool published)
    {
        lock (gate)
        {
            coinPublication = published ? coinPublication ?? Guid.NewGuid() : null;
        }
        Console.WriteLine(published ? "TestGame 金幣欄位已公開。" : "TestGame 金幣欄位已隱藏。");
    }

    private void Locate(ReadOnlySpan<byte> fieldId, Span<byte> response)
    {
        response.Clear();
        lock (gate)
        {
            if (!fieldId.SequenceEqual("coins"u8) || coinPublication is not { } publication)
            {
                response[0] = 1;
                return;
            }

            publication.TryWriteBytes(response.Slice(1, PublicationSize));
            BinaryPrimitives.WriteInt32LittleEndian(response[(1 + PublicationSize)..], Marshal.ReadInt32(coinAddress));
        }
    }
}
