namespace FootballEngine.Client.Match3D

open System.Numerics
open Silk.NET.WebGPU

/// Reversed depth: the near plane maps to 1 and the far plane to 0 in a float buffer. Float precision is densest
/// near 0, which cancels the perspective crowding at the lens, so resolution stays near-constant with distance. A
/// 24-bit buffer resolved 6 mm at 100 m and 2.4 cm at 200 m: board screens and fascias a few millimetres off their
/// housings flickered through them in the far stands.
module ReversedDepth =
    let format = TextureFormat.Depth32float
    let clear = 0.0f
    let nearer = CompareFunction.Greater
    let nearerOrEqual = CompareFunction.GreaterEqual

    /// Clip depth z becomes w - z, so [0, 1] runs far to near.
    let reverse = ViewerCamera.reverseMatrix
