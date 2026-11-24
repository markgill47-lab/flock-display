using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace FlockDisplay
{
    /// <summary>
    /// HDRP Custom Pass. Draws every boid with one procedural draw call (6 vertices per boid)
    /// into the camera color buffer before post-processing, so bloom applies.
    /// </summary>
    [System.Serializable]
    public sealed class BoidDrawPass : CustomPass
    {
        protected override void Execute(CustomPassContext ctx)
        {
            var flock = FlockController.Instance;
            if (flock == null) return;
            int count = flock.DrawCount;
            if (count == 0) return;

            ctx.cmd.DrawProcedural(Matrix4x4.identity, flock.DrawMaterial, 0, MeshTopology.Triangles, count * 6, 1);
        }
    }
}
