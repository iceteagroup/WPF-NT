// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using Android.Opengl;
using Android.OS;
using Java.Nio;
using SurfaceTexture = Android.Graphics.SurfaceTexture;

namespace WpfNt.Platform.Android;

/// <summary>
/// A decoder's frames through the GPU (<see cref="AndroidMediaPlayer"/>): the player renders into a
/// <c>SurfaceTexture</c> (an external OpenGL ES texture), which is drawn into an offscreen surface of the video's size
/// and read back as RGBA, then turned into BGRA rows top to bottom. Whatever the decoder produces (YUV layouts, formats
/// only the GPU reads, such as the emulator's decoders), the GPU samples it with the right colour conversion. Everything
/// runs on the media thread (the handler's), which owns the OpenGL ES context.
/// </summary>
internal sealed class SurfaceTextureFrames : Java.Lang.Object, SurfaceTexture.IOnFrameAvailableListener
{
    private const string VertexShader =
        "attribute vec4 aPosition;\n" +
        "attribute vec4 aTexCoord;\n" +
        "uniform mat4 uTexMatrix;\n" +
        "varying vec2 vTexCoord;\n" +
        "void main() {\n" +
        "  gl_Position = aPosition;\n" +
        "  vTexCoord = (uTexMatrix * aTexCoord).xy;\n" +
        "}\n";

    private const string FragmentShader =
        "#extension GL_OES_EGL_image_external : require\n" +
        "precision mediump float;\n" +
        "varying vec2 vTexCoord;\n" +
        "uniform samplerExternalOES sTexture;\n" +
        "void main() {\n" +
        "  gl_FragColor = texture2D(sTexture, vTexCoord);\n" +
        "}\n";

    private readonly int _width;
    private readonly int _height;
    private readonly Action<byte[], int, int, long> _onFrame;
    private readonly float[] _texMatrix = new float[16];
    private EGLDisplay? _display;
    private EGLContext? _context;
    private EGLSurface? _surface;
    private SurfaceTexture? _texture;
    private int _textureId;
    private int _program;
    private int _position;
    private int _texCoord;
    private int _texMatrixLocation;
    private FloatBuffer? _quad;
    private FloatBuffer? _quadTex;
    private ByteBuffer? _readback;
    private bool _disposed;

    private SurfaceTextureFrames(int width, int height, Action<byte[], int, int, long> onFrame)
    {
        _width = width;
        _height = height;
        _onFrame = onFrame;
    }

    /// <summary>Gets the surface the player renders into.</summary>
    internal global::Android.Views.Surface? Surface { get; private set; }

    /// <summary>
    /// Sets up OpenGL ES and the texture on the calling thread (the handler's), or returns null when that fails (the
    /// caller reads frames another way). <paramref name="onFrame"/> gets each frame (BGRA pixels, width, height,
    /// timestamp in nanoseconds) on that thread.
    /// </summary>
    internal static SurfaceTextureFrames? TryCreate(int width, int height, Handler handler, Action<byte[], int, int, long> onFrame)
    {
        var frames = new SurfaceTextureFrames(width, height, onFrame);
        try
        {
            if (frames.Initialize(handler))
            {
                return frames;
            }
        }
        catch (Exception e)
        {
            global::Android.Util.Log.Warn("WpfNt", $"media: OpenGL ES frames unavailable: {e.Message}");
        }

        frames.Dispose();
        return null;
    }

    private bool Initialize(Handler handler)
    {
        _display = EGL14.EglGetDisplay(EGL14.EglDefaultDisplay);
        int[] version = new int[2];
        if (_display is null || _display == EGL14.EglNoDisplay || !EGL14.EglInitialize(_display, version, 0, version, 1))
        {
            return Fail("eglInitialize");
        }

        int[] configAttributes =
        [
            EGL14.EglRedSize, 8,
            EGL14.EglGreenSize, 8,
            EGL14.EglBlueSize, 8,
            EGL14.EglAlphaSize, 8,
            EGL14.EglRenderableType, EGL14.EglOpenglEs2Bit,
            EGL14.EglSurfaceType, EGL14.EglPbufferBit,
            EGL14.EglNone,
        ];
        var configs = new EGLConfig[1];
        int[] count = new int[1];
        if (!EGL14.EglChooseConfig(_display, configAttributes, 0, configs, 0, 1, count, 0) || count[0] < 1 || configs[0] is not { } config)
        {
            return Fail("eglChooseConfig");
        }

        _context = EGL14.EglCreateContext(_display, config, EGL14.EglNoContext, [EGL14.EglContextClientVersion, 2, EGL14.EglNone], 0);
        if (_context is null || _context == EGL14.EglNoContext)
        {
            return Fail("eglCreateContext");
        }

        _surface = EGL14.EglCreatePbufferSurface(_display, config, [EGL14.EglWidth, _width, EGL14.EglHeight, _height, EGL14.EglNone], 0);
        if (_surface is null || _surface == EGL14.EglNoSurface || !EGL14.EglMakeCurrent(_display, _surface, _surface, _context))
        {
            return Fail("eglCreatePbufferSurface/eglMakeCurrent");
        }

        _program = CreateProgram();
        if (_program == 0)
        {
            return Fail("shaders");
        }

        _position = GLES20.GlGetAttribLocation(_program, "aPosition");
        _texCoord = GLES20.GlGetAttribLocation(_program, "aTexCoord");
        _texMatrixLocation = GLES20.GlGetUniformLocation(_program, "uTexMatrix");

        // A full-surface quad; texture coordinates with (0, 0) at the bottom left, as the texture matrix expects.
        _quad = Floats([-1, -1, 1, -1, -1, 1, 1, 1]);
        _quadTex = Floats([0, 0, 1, 0, 0, 1, 1, 1]);
        _readback = ByteBuffer.AllocateDirect(_width * _height * 4)!.Order(ByteOrder.NativeOrder()!)!;

        int[] textures = new int[1];
        GLES20.GlGenTextures(1, textures, 0);
        _textureId = textures[0];
        int external = GLES11Ext.GlTextureExternalOes;
        GLES20.GlBindTexture(external, _textureId);
        GLES20.GlTexParameteri(external, GLES20.GlTextureMinFilter, GLES20.GlLinear);
        GLES20.GlTexParameteri(external, GLES20.GlTextureMagFilter, GLES20.GlLinear);
        GLES20.GlTexParameteri(external, GLES20.GlTextureWrapS, GLES20.GlClampToEdge);
        GLES20.GlTexParameteri(external, GLES20.GlTextureWrapT, GLES20.GlClampToEdge);

        _texture = new SurfaceTexture(_textureId);
        _texture.SetDefaultBufferSize(_width, _height);
        _texture.SetOnFrameAvailableListener(this, handler);
        Surface = new global::Android.Views.Surface(_texture);
        return true;
    }

    private static bool Fail(string step)
    {
        global::Android.Util.Log.Warn("WpfNt", $"media: OpenGL ES frames unavailable ({step} failed, EGL error 0x{EGL14.EglGetError():X})");
        return false;
    }

    private static FloatBuffer Floats(float[] values)
    {
        FloatBuffer buffer = ByteBuffer.AllocateDirect(values.Length * 4)!.Order(ByteOrder.NativeOrder()!)!.AsFloatBuffer()!;
        buffer.Put(values);
        buffer.Position(0);
        return buffer;
    }

    private static int CreateProgram()
    {
        int vertex = CompileShader(GLES20.GlVertexShader, VertexShader);
        int fragment = CompileShader(GLES20.GlFragmentShader, FragmentShader);
        if (vertex == 0 || fragment == 0)
        {
            return 0;
        }

        int program = GLES20.GlCreateProgram();
        GLES20.GlAttachShader(program, vertex);
        GLES20.GlAttachShader(program, fragment);
        GLES20.GlLinkProgram(program);
        int[] status = new int[1];
        GLES20.GlGetProgramiv(program, GLES20.GlLinkStatus, status, 0);
        if (status[0] == 0)
        {
            global::Android.Util.Log.Warn("WpfNt", $"media: shader program: {GLES20.GlGetProgramInfoLog(program)}");
            GLES20.GlDeleteProgram(program);
            return 0;
        }

        return program;
    }

    private static int CompileShader(int type, string source)
    {
        int shader = GLES20.GlCreateShader(type);
        GLES20.GlShaderSource(shader, source);
        GLES20.GlCompileShader(shader);
        int[] status = new int[1];
        GLES20.GlGetShaderiv(shader, GLES20.GlCompileStatus, status, 0);
        if (status[0] == 0)
        {
            global::Android.Util.Log.Warn("WpfNt", $"media: shader: {GLES20.GlGetShaderInfoLog(shader)}");
            GLES20.GlDeleteShader(shader);
            return 0;
        }

        return shader;
    }

    /// <summary>A decoded frame reached the texture (media thread): drawn, read back and published.</summary>
    void SurfaceTexture.IOnFrameAvailableListener.OnFrameAvailable(SurfaceTexture? surfaceTexture)
    {
        if (_disposed || _texture is null || _readback is null)
        {
            return;
        }

        try
        {
            _texture.UpdateTexImage();
            _texture.GetTransformMatrix(_texMatrix);
            byte[] pixels = Draw();
            _onFrame(pixels, _width, _height, _texture.Timestamp);
        }
        catch (Exception e)
        {
            // A lost context or a released texture: this frame is skipped.
            global::Android.Util.Log.Warn("WpfNt", $"media: frame not read back: {e.Message}");
        }
    }

    private unsafe byte[] Draw()
    {
        GLES20.GlViewport(0, 0, _width, _height);
        GLES20.GlUseProgram(_program);
        GLES20.GlActiveTexture(GLES20.GlTexture0);
        GLES20.GlBindTexture(GLES11Ext.GlTextureExternalOes, _textureId);
        GLES20.GlUniformMatrix4fv(_texMatrixLocation, 1, false, _texMatrix, 0);
        GLES20.GlVertexAttribPointer(_position, 2, GLES20.GlFloat, false, 0, _quad);
        GLES20.GlEnableVertexAttribArray(_position);
        GLES20.GlVertexAttribPointer(_texCoord, 2, GLES20.GlFloat, false, 0, _quadTex);
        GLES20.GlEnableVertexAttribArray(_texCoord);
        GLES20.GlDrawArrays(GLES20.GlTriangleStrip, 0, 4);
        _readback!.Position(0);
        GLES20.GlReadPixels(0, 0, _width, _height, GLES20.GlRgba, GLES20.GlUnsignedByte, _readback);

        // RGBA rows bottom to top (OpenGL) to opaque BGRA rows top to bottom.
        byte* source = (byte*)_readback.GetDirectBufferAddress();
        byte[] pixels = new byte[_width * _height * 4];
        int stride = _width * 4;
        fixed (byte* target = pixels)
        {
            for (int row = 0; row < _height; row++)
            {
                byte* src = source + ((_height - 1 - row) * stride);
                byte* dst = target + (row * stride);
                for (int x = 0; x < stride; x += 4)
                {
                    dst[x] = src[x + 2];
                    dst[x + 1] = src[x + 1];
                    dst[x + 2] = src[x];
                    dst[x + 3] = 0xFF;
                }
            }
        }

        return pixels;
    }

    /// <summary>Releases the texture, the surface and OpenGL ES (media thread).</summary>
    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            try
            {
                _texture?.SetOnFrameAvailableListener(null);
                Surface?.Release();
                _texture?.Release();
                if (_display is not null && _context is not null && _context != EGL14.EglNoContext)
                {
                    if (_textureId != 0)
                    {
                        GLES20.GlDeleteTextures(1, [_textureId], 0);
                    }

                    if (_program != 0)
                    {
                        GLES20.GlDeleteProgram(_program);
                    }

                    EGL14.EglMakeCurrent(_display, EGL14.EglNoSurface, EGL14.EglNoSurface, EGL14.EglNoContext);
                    if (_surface is not null && _surface != EGL14.EglNoSurface)
                    {
                        EGL14.EglDestroySurface(_display, _surface);
                    }

                    EGL14.EglDestroyContext(_display, _context);
                }
            }
            catch (Exception e)
            {
                global::Android.Util.Log.Warn("WpfNt", $"media: releasing OpenGL ES: {e.Message}");
            }

            Surface = null;
            _texture = null;
            _surface = null;
            _context = null;
        }

        base.Dispose(disposing);
    }
}
