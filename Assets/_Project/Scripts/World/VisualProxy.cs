using UnityEngine;

namespace Survival.World
{
    /// <summary>
    /// Put on a greybox collider whose own renderer is hidden and whose look comes from separate
    /// art (a Synty prop). Effects that act on "the renderer of what was hit" (the occluder fade)
    /// use these renderers instead.
    /// </summary>
    public class VisualProxy : MonoBehaviour
    {
        public Renderer[] renderers;
    }
}
