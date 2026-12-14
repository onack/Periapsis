// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;

// Plan 1634: the engine's old web-request class (RasterPropMonitor loads its shader bundle with it: modsigs, UnityEngine.WWW in
// UnityEngine.UnityWebRequestWWWModule). Only local files are read: a "file://" address (or a plain path) loads at once; any other address fails with an
// error, as the layer makes no network request.
namespace UnityEngine
{
    /// <summary>A request for a local file, complete when made.</summary>
    public class WWW : IDisposable
    {
        private readonly string _path;
        private AssetBundle _bundle;

        public WWW(string url)
        {
            this.url = url ?? "";
            if (this.url.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
                _path = Uri.TryCreate(this.url, UriKind.Absolute, out var u) ? u.LocalPath : this.url.Substring("file://".Length);
            else if (!this.url.Contains("://"))
                _path = this.url;
            if (_path == null)
                error = "the layer reads local files only";
            else if (!System.IO.File.Exists(_path))
                error = "file not found: " + _path;
        }

        public string url { get; }

        /// <summary>Null when the file was found.</summary>
        public string error { get; }

        public bool isDone => true;

        public float progress => 1f;

        public byte[] bytes => error == null ? System.IO.File.ReadAllBytes(_path) : Array.Empty<byte>();

        public string text => error == null ? System.IO.File.ReadAllText(_path) : "";

        /// <summary>The file as an asset bundle (loaded on first ask), or null.</summary>
        public AssetBundle assetBundle => error == null ? _bundle ??= AssetBundle.LoadFromFile(_path) : null;

        /// <summary>Decodes the file (PNG) into <paramref name="tex"/> (the background-simulation mod loads its icons this way); nothing when the file was not found.</summary>
        public void LoadImageIntoTexture(Texture2D tex)
        {
            if (error == null && tex != null)
                ImageConversion.LoadImage(tex, bytes);
        }

        public void Dispose()
        {
        }
    }
}
