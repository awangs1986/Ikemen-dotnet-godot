using System;
using System.Threading;

namespace Ikemen.Godot;

/// <summary>Zero-based source PCM built in blocks so a track change can stop allocation and synthesis.</summary>
internal sealed class MusicRamBuffer
{
    internal delegate int RenderFrames(Span<float> left, Span<float> right);

    private const int BlockFrames = 8192;
    private readonly record struct Block(float[] Left, float[] Right);

    private readonly Block[] blocks;
    internal int Length { get; }

    private MusicRamBuffer(Block[] blocks, int length)
    {
        this.blocks = blocks;
        Length = length;
    }

    internal static MusicRamBuffer? Decode(int length, RenderFrames render, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (length <= 0) return null;
        var blocks = new Block[1 + (length - 1) / BlockFrames];
        int written = 0;
        for (int i = 0; i < blocks.Length; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            int count = Math.Min(length - written, BlockFrames);
            var block = new Block(new float[count], new float[count]);
            blocks[i] = block;
            int decoded = render(block.Left, block.Right);
            written += decoded;
            if (decoded < count) break;
        }
        return written > 0 ? new(blocks, written) : null;
    }

    internal void CopyFrames(int position, Span<float> left, Span<float> right)
    {
        while (!left.IsEmpty)
        {
            var block = blocks[position / BlockFrames];
            int offset = position % BlockFrames;
            int count = Math.Min(left.Length, block.Left.Length - offset);
            block.Left.AsSpan(offset, count).CopyTo(left);
            block.Right.AsSpan(offset, count).CopyTo(right);
            left = left[count..];
            right = right[count..];
            position += count;
        }
    }
}
