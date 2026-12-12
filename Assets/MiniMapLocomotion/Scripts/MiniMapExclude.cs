using UnityEngine;

namespace MiniMapLocomotion
{
    /// <summary>
    /// Put this on any object (it also covers all its children) that should NOT appear on the
    /// mini-map, e.g. far-away scenery, sky decorations or debug objects.
    /// </summary>
    [DisallowMultipleComponent]
    public class MiniMapExclude : MonoBehaviour { }
}
