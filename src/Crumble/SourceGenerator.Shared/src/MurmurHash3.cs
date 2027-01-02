using System.Runtime.CompilerServices;

namespace _42.Crumble.SourceGenerator;

// the code stays as its author formatted it, and each generator that compiles it would report the same again
#pragma warning disable SA1001, SA1003, SA1008, SA1009, SA1407, SA1503

/// <summary>
/// <para>
/// MurmurHash3 x86 32-bit variant, for the keys of crumbs.
/// </para>
/// <para>
/// From MurmurHash.Net (https://github.com/odinmillion/MurmurHash.Net), Copyright (c) 2019 Evgeny Yuryev,
/// under the MIT License (the full text is in THIRD-PARTY-NOTICES.md at the root of the repository).
/// Changed here: a static class, the default seed, and the block read through an array, so it builds on netstandard2.0.
/// </para>
/// </summary>
internal static class MurmurHash3
{
    public static uint Hash32(ReadOnlySpan<byte> bytes, uint seed = 4242424243U)
    {
        var length = bytes.Length;
        var h1 = seed;
        var remainder = length & 3;
        var position = length - remainder;
        for (var start = 0; start < position; start += 4)
            h1 = (uint) ((int) RotateLeft(h1 ^ RotateLeft(BitConverter.ToUInt32(bytes.Slice(start, 4).ToArray(), 0) * 3432918353U,15) * 461845907U, 13) * 5 - 430675100);

        if (remainder > 0)
        {
            uint num = 0;
            switch (remainder)
            {
                case 1:
                    num ^= (uint) bytes[position];
                    break;
                case 2:
                    num ^= (uint) bytes[position + 1] << 8;
                    goto case 1;
                case 3:
                    num ^= (uint) bytes[position + 2] << 16;
                    goto case 2;
            }

            h1 ^= RotateLeft(num * 3432918353U, 15) * 461845907U;
        }

        h1 = FMix(h1 ^ (uint) length);

        return h1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static uint RotateLeft(uint x, byte r)
    {
        return x << (int) r | x >> 32 - (int) r;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static uint FMix(uint h)
    {
        h = (uint) (((int) h ^ (int) (h >> 16)) * -2048144789);
        h = (uint) (((int) h ^ (int) (h >> 13)) * -1028477387);
        return h ^ h >> 16;
    }
}
