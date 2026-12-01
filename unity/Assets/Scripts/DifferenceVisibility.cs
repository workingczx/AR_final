using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Samples composited red pixels after the camera has applied mesh depth.</summary>
public sealed class DifferenceVisibility : MonoBehaviour
{
    RenderTexture source, sample;
    bool pending, eligible, circular;
    uint generation;
    float nextSample;
    public bool Visible { get; private set; }

    public void Configure(RenderTexture image) => source = image;

    public void SetEligibility(bool enabled, bool circle)
    {
        if (eligible == enabled && circular == circle) return;
        generation++;
        eligible = enabled;
        circular = circle;
        Visible = false;
    }

    void LateUpdate()
    {
        if (!eligible || pending || !SystemInfo.supportsAsyncGPUReadback || !source.IsCreated() ||
            Time.unscaledTime < nextSample) return;
        nextSample = Time.unscaledTime + .25f;
        if (sample == null) sample = new RenderTexture(128,96,0,RenderTextureFormat.ARGB32);
        Graphics.Blit(source,sample);
        uint revision = generation;
        pending = true;
        AsyncGPUReadback.Request(sample,0,TextureFormat.RGBA32,request => {
            pending = false;
            if (this == null || !eligible || revision != generation || request.hasError) return;
            var pixels = request.GetData<Color32>();
            bool found = false;
            for (int i = 0; i < pixels.Length; i++)
            {
                float x = ((i%128+.5f)/128*2-1)*4/3f;
                float y = (i/128+.5f)/96*2-1;
                if (circular && x*x+y*y > 1) continue;
                if (IsOverlayPixel(pixels[i]))
                {
                    found = true;
                    break;
                }
            }
            Visible = found;
        });
    }

    public static bool IsOverlayPixel(Color32 pixel) =>
        pixel.r > 105 && pixel.r > 1.40f*pixel.g && Mathf.Abs(pixel.g-pixel.b) < .12f*pixel.r;

    void OnDestroy()
    {
        if (sample == null) return;
        sample.Release();
        if (Application.isPlaying) Destroy(sample);
        else DestroyImmediate(sample);
    }
}
