using UnityEngine;

namespace Perrinn424.CameraSystem
{
    [RequireComponent(typeof(Camera))]
    internal sealed class RearViewMirror : MonoBehaviour
    {
        private void OnRenderImage(RenderTexture source, RenderTexture destination)
        {
            Graphics.Blit(source, destination, new Vector2(-1, 1), Vector2.right);
        }
    }
}
