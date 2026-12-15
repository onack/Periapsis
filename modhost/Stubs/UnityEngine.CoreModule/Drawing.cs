// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using Periapsis.ModHost.Native.Engine;

// Plan 1628: immediate-mode drawing (GL), the logger interfaces, quality settings and two renderers, as the load census ranked them (SCANsat,
// RasterPropMonitor, ModuleManager). Names and signatures are the corpus's member references (modsigs) and the engine vendor's public script
// reference; behaviour is ours. Nothing is drawn through the stand-in: GL calls are accepted and dropped [H].
namespace UnityEngine
{
    /// <summary>Immediate-mode drawing. Calls are counted (<see cref="PeriapsisVertexCount"/>) and dropped: the layer has no renderer [H].</summary>
    public static partial class GL
    {
        public const int LINES = 1;
        public const int LINE_STRIP = 2;
        public const int TRIANGLES = 4;
        public const int TRIANGLE_STRIP = 5;
        public const int QUADS = 7;

        /// <summary>Plan 1628 (not a loader literal): vertices given since the process started.</summary>
        public static long PeriapsisVertexCount { get; private set; }

        public static void Begin(int mode)
        {
        }

        public static void End()
        {
        }

        public static void Color(Color c)
        {
        }

        public static void Vertex(Vector3 v) => PeriapsisVertexCount++;

        public static void Vertex3(float x, float y, float z) => PeriapsisVertexCount++;

        public static void PushMatrix()
        {
        }

        // Plan 1634 (RasterPropMonitor): clearing, the projection and the viewport. Plan 1644: a clear fills the active render texture's pixels.
        public static void Clear(bool clearDepth, bool clearColor, Color backgroundColor)
        {
            if (clearColor && RenderTexture.active is { } rt)
                SoftRaster.Fill(rt, backgroundColor);
        }

        public static void LoadProjectionMatrix(Matrix4x4 mat)
        {
        }

        public static void Viewport(Rect pixelRect)
        {
        }

        public static void PopMatrix()
        {
        }

        public static void LoadOrtho()
        {
        }

        // Plan 1644: the pixel matrix is kept (a mesh drawn now maps through it).
        public static void LoadPixelMatrix(float left, float right, float bottom, float top) => SoftRaster.PixelMatrix = (left, right, bottom, top);

        public static void LoadPixelMatrix() => SoftRaster.PixelMatrix = null;
    }

    /// <summary>Marks an image effect to run before transparent geometry (an attribute; no effect here).</summary>
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class ImageEffectOpaque : Attribute
    {
    }

    /// <summary>A log line's kind (script reference order [P]).</summary>
    public enum LogType
    {
        Error = 0,
        Assert = 1,
        Warning = 2,
        Log = 3,
        Exception = 4,
    }

    public interface ILogHandler
    {
        void LogFormat(LogType logType, Object context, string format, params object[] args);

        void LogException(Exception exception, Object context);
    }

    public interface ILogger : ILogHandler
    {
        ILogHandler logHandler { get; set; }

        bool logEnabled { get; set; }

        void Log(LogType logType, object message);

        /// <summary>Plan 1751 (Kerbal Attachment System): a formatted message without a context object.</summary>
        void LogFormat(LogType logType, string format, params object[] args);
    }

    /// <summary>Plan 1628: the logger behind <see cref="Debug.unityLogger"/>: forwards to its handler.</summary>
    public class Logger : ILogger
    {
        public Logger(ILogHandler logHandler) => this.logHandler = logHandler;

        public ILogHandler logHandler { get; set; }

        public bool logEnabled { get; set; } = true;

        public void Log(LogType logType, object message)
        {
            if (logEnabled)
                logHandler?.LogFormat(logType, null, "{0}", message);
        }

        public void LogFormat(LogType logType, string format, params object[] args)
        {
            if (logEnabled)
                logHandler?.LogFormat(logType, null, format, args);
        }

        public void LogFormat(LogType logType, Object context, string format, params object[] args)
        {
            if (logEnabled)
                logHandler?.LogFormat(logType, context, format, args);
        }

        public void LogException(Exception exception, Object context)
        {
            if (logEnabled)
                logHandler?.LogException(exception, context);
        }
    }

    /// <summary>Plan 1628 (not a loader literal): the default handler: writes into the runtime's log.</summary>
    internal sealed class RuntimeLogHandler : ILogHandler
    {
        public void LogFormat(LogType logType, Object context, string format, params object[] args)
        {
            var text = args == null || args.Length == 0 ? format : string.Format(System.Globalization.CultureInfo.InvariantCulture, format ?? "", args);
            var kind = logType switch
            {
                LogType.Error or LogType.Assert => LogKind.Error,
                LogType.Exception => LogKind.Exception,
                LogType.Warning => LogKind.Warning,
                _ => LogKind.Info,
            };
            EngineRuntime.Current.Write(kind, text);
        }

        public void LogException(Exception exception, Object context) => EngineRuntime.Current.Write(LogKind.Exception, exception);
    }

    /// <summary>Plan 1845: the shadow projection Kopernicus's ShadowMan picks (names only; the stock enum's values are not read).</summary>
    public enum ShadowProjection
    {
        CloseFit = 0,
        StableFit = 1,
    }

    /// <summary>Quality settings (ModuleManager sets vertical sync around its load). Kept, not applied: the head owns the display [H].</summary>
    public static class QualitySettings
    {
        public static int vSyncCount { get; set; } = 1;

        /// <summary>Plan 2367: the pixel light count Deferred sets at its scene load (kept, not applied: the head owns the lights).</summary>
        public static int pixelLightCount { get; set; } = 4;

        /// <summary>Plan 1845: the shadow projection and distance Kopernicus's ShadowMan sets at start (kept, not applied: the head owns the GPU) [H].</summary>
        public static ShadowProjection shadowProjection { get; set; } = ShadowProjection.CloseFit;

        public static float shadowDistance { get; set; } = 150f;

        /// <summary>Plan 1848: the four-cascade split Kopernicus's TweakShadowCascades reads and logs at start (kept, not applied; the value is the
        /// engine's default split, not read from the install) [H].</summary>
        public static Vector3 shadowCascade4Split { get; set; } = new Vector3(0.067f, 0.2f, 0.467f);

        /// <summary>Plan 1835: the upload buffer the texture loader reads and sets at start (values kept, not applied; the head owns the GPU).</summary>
        public static int asyncUploadBufferSize { get; set; } = 4;

        /// <summary>Plan 1835: the persistent upload buffer flag the texture loader sets at start (kept, not applied).</summary>
        public static bool asyncUploadPersistentBuffer { get; set; }
    }

    /// <summary>A 2D sprite renderer (type and sprite only).</summary>
    public sealed class SpriteRenderer : Renderer
    {
        public Sprite sprite { get; set; }
    }

    /// <summary>A trail renderer: its settings are kept, nothing is drawn [H].</summary>
    public sealed class TrailRenderer : Renderer
    {
        public float time { get; set; } = 5f;

        public float startWidth { get; set; } = 1f;

        public float endWidth { get; set; }

        public Color startColor { get; set; } = new Color(1f, 1f, 1f, 1f);

        public Color endColor { get; set; } = new Color(1f, 1f, 1f, 1f);

        public Gradient colorGradient { get; set; }

        public AnimationCurve widthCurve { get; set; }

        public void Clear()
        {
        }
    }
}
