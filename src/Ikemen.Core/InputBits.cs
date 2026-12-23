using System;

namespace Ikemen.Core;

// Bit order and signed 16-bit storage follow Ikemen GO v1.0.0 input.go.
[Flags]
public enum InputBits : short
{
    None = 0,
    Up = 1 << 0,
    Down = 1 << 1,
    Left = 1 << 2,
    Right = 1 << 3,
    A = 1 << 4,
    B = 1 << 5,
    C = 1 << 6,
    X = 1 << 7,
    Y = 1 << 8,
    Z = 1 << 9,
    S = 1 << 10,
    D = 1 << 11,
    W = 1 << 12,
    M = 1 << 13,
}
