namespace FootballEngine.Client.Match3D

open System.Numerics

/// Root slots index the transform table that the shader reads through each vertex's root index. The numbers are a
/// contract with StadiumAsset (static stadium geometry uses slot 23) and with the carrier marker batch.
module SceneRoot =
    let playerCount = 22
    let teamSize = 11
    let awayFirst = 11
    let ball = 22
    let stadium = 23
    let carrierMarker = 24
    /// Referee, near assistant and far assistant, after the fixed slots so the stadium and marker contracts hold.
    let officialFirst = 25
    let officialCount = 3
    let count = 28
    /// Joint palettes are packed: the players' slots, then the officials' straight after, skipping the fixed roots
    /// between them, which carry no skeleton.
    let paletteSlots = playerCount + officialCount
    let officialPalette = playerCount

    let ofPalette slot =
        if slot < officialPalette then
            slot
        else
            officialFirst + slot - officialPalette

    /// Kit vertices carry this instead of a slot: their transform comes from the instance storage buffer.
    let instanced = System.UInt32.MaxValue

type CameraState =
    {
        /// Unjittered view-projection used for culling, shadow fitting, overlays and temporal reprojection.
        ViewProjection: Matrix4x4
        /// Sub-pixel jittered view-projection used by scene rasterization.
        JitteredViewProjection: Matrix4x4
        Inverse: Matrix4x4
        Position: Vector3
        Forward: Vector3
        NearPlane: float32
        FarPlane: float32
        FieldOfView: float32
        Aspect: float32
        /// Rows of the picture the scene is drawn into, before it is enlarged to the window.
        PictureHeight: int
    }

type SunState =
    {
        Direction: Vector3
        Radiance: Vector3
        EnvironmentIntensity: float32
        /// Shares from 0 to 1: how far night, cloud and water have taken over, and how hard it is raining.
        Night: float32
        Cloud: float32
        Wet: float32
        Rain: float32
    }

/// Everything the GPU needs for one frame's scene. Built once per frame; the renderer only copies it to buffers.
type SceneFrame =
    {
        Camera: CameraState
        Sun: SunState
        LightViewProjection: Matrix4x4
        /// The same sun over the moving casters' map, fitted to what the camera sees this frame.
        MovingLightViewProjection: Matrix4x4
        /// Wrapped to one hour so the float32 grass-wind phase keeps its precision over a long session.
        TimeSeconds: float
        RootTransforms: Matrix4x4[]
        /// Borrowed from the caller's palette buffer, which the evaluator rewrites every frame. The renderer uploads it
        /// within the same call, so a copy here would only add a per-frame allocation of every joint matrix.
        JointPalettes: Matrix4x4[]
        /// `GroundContact`: heel and ball of every boot, borrowed like the root transforms.
        Contacts: Vector4[]
        /// `HairSwing`: how far each palette slot's loose hair trails his head, borrowed like the root transforms.
        Hair: Vector4[]
        ShowGrassDetail: bool
        /// BoardSchedule.pack: per ring (current layer, next layer, slide, unused).
        BoardPerimeter: Vector4
        BoardFascia: Vector4
    }
