using System;
using Silk.NET.OpenGL;

namespace TranSimCS.Render {
    public readonly record struct GpuInfo(
        string Vendor,
        string Renderer,
        string OpenGlVersion,
        string ShadingLanguageVersion) {
        public override string ToString() =>
            $"{Renderer} ({Vendor})\n" +
            $"OpenGL: {OpenGlVersion}\n" +
            $"GLSL: {ShadingLanguageVersion}";
    }

    public static class GpuInfoUtility {
        public static GpuInfo GetGpuInfo(this GL gl) {
            ArgumentNullException.ThrowIfNull(gl);

            return new GpuInfo(
                Vendor: gl.GetStringS(StringName.Vendor),
                Renderer: gl.GetStringS(StringName.Renderer),
                OpenGlVersion: gl.GetStringS(StringName.Version),
                ShadingLanguageVersion:
                    gl.GetStringS(StringName.ShadingLanguageVersion)
            );
        }
    }

}
