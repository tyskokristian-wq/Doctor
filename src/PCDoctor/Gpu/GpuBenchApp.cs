using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using PCDoctor.Core.Benchmarks;
using PCDoctor.Core.Models;
using PCDoctor.Core.Services;
using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;

namespace PCDoctor.Gpu;

/// <summary>
/// 3D-бенчмарк, запускается в отдельном процессе: PCDoctor.exe --gpubench --out file.json ...
/// Отдельный процесс = чистый контекст OpenGL, полноэкранный режим как в играх и
/// никакого влияния интерфейса WPF на замеры.
/// </summary>
public static class GpuBenchApp
{
    public sealed class Options
    {
        public string OutPath = Path.Combine(Path.GetTempPath(), "pcdoctor-gpubench.json");
        public List<string> Scenes = new() { "raymarch", "instanced", "cpu" };
        public double SecondsPerScene = 25;
        public double WarmupSeconds = 3;
        public string Mode = "fullscreen"; // fullscreen | 1080 | 720
        public bool Stress;
    }

    public static Options Parse(string[] args)
    {
        var o = new Options();
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            string Next() => i + 1 < args.Length ? args[++i] : "";
            switch (a)
            {
                case "--out": o.OutPath = Next(); break;
                case "--scenes": o.Scenes = Next().Split(',', StringSplitOptions.RemoveEmptyEntries).ToList(); break;
                case "--seconds": o.SecondsPerScene = double.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture); break;
                case "--warmup": o.WarmupSeconds = double.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture); break;
                case "--mode": o.Mode = Next(); break;
                case "--stress": o.Stress = true; break;
            }
        }
        return o;
    }

    public static int Run(string[] args)
    {
        var opts = Parse(args);
        var result = new GpuBenchResult();
        try
        {
            var runner = new Runner(opts, result);
            runner.Run();
        }
        catch (Exception ex)
        {
            result.Success = false;
            result.Error = ex.ToString();
        }
        try
        {
            File.WriteAllText(opts.OutPath, System.Text.Json.JsonSerializer.Serialize(result, Json.Options));
        }
        catch { return 2; }
        return result.Success ? 0 : 1;
    }

    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool SetDllDirectory(string path);

    /// <summary>Гарантирует, что glfw3.dll загружен: рядом с exe или распакованный из ресурсов.</summary>
    private static void EnsureGlfw()
    {
        var local = Path.Combine(AppContext.BaseDirectory, "glfw3.dll");
        string path = local;
        if (!File.Exists(local))
        {
            var dir = Path.Combine(AppPaths.ToolsDir, "native");
            Directory.CreateDirectory(dir);
            path = Path.Combine(dir, "glfw3.dll");
            using var res = typeof(GpuBenchApp).Assembly.GetManifestResourceStream("native.glfw3.dll")
                            ?? throw new InvalidOperationException("Встроенный glfw3.dll не найден");
            if (!File.Exists(path) || new FileInfo(path).Length != res.Length)
            {
                using var fs = File.Create(path);
                res.CopyTo(fs);
            }
            SetDllDirectory(dir);
        }
        NativeLibrary.Load(path);
    }

    private interface IScene : IDisposable
    {
        string Id { get; }
        string Name { get; }
        void Init(GL gl);
        void Render(GL gl, float time, int width, int height);
    }

    private sealed class Runner
    {
        private readonly Options _o;
        private readonly GpuBenchResult _r;
        private IWindow? _window;
        private GL? _gl;
        private readonly List<IScene> _scenes = new();
        private int _sceneIndex = -1;
        private readonly Stopwatch _sceneClock = new();
        private readonly Stopwatch _frameClock = new();
        private readonly List<double> _frameTimes = new(100_000);
        private bool _measuring;
        private int _width, _height;

        public Runner(Options o, GpuBenchResult r) { _o = o; _r = r; }

        public void Run()
        {
            EnsureGlfw();
            // Явная регистрация платформы: в single-file сборке автопоиск через рефлексию может не сработать
            Silk.NET.Windowing.Glfw.GlfwWindowing.RegisterPlatform();
            Silk.NET.Input.Glfw.GlfwInput.RegisterPlatform();
            int sw = GetSystemMetrics(0), sh = GetSystemMetrics(1);
            var opts = WindowOptions.Default;
            opts.Title = "PC Doctor — 3D тест (Esc — прервать)";
            opts.VSync = false;
            opts.FramesPerSecond = 0;
            opts.UpdatesPerSecond = 0;
            opts.API = new GraphicsAPI(ContextAPI.OpenGL, ContextProfile.Core, ContextFlags.ForwardCompatible, new APIVersion(3, 3));
            opts.PreferredDepthBufferBits = 24;
            switch (_o.Mode)
            {
                case "1080":
                    opts.Size = new Vector2D<int>(Math.Min(1920, sw), Math.Min(1080, sh));
                    opts.WindowBorder = WindowBorder.Fixed;
                    break;
                case "720":
                    opts.Size = new Vector2D<int>(1280, 720);
                    opts.WindowBorder = WindowBorder.Fixed;
                    break;
                default:
                    opts.Size = new Vector2D<int>(sw > 0 ? sw : 1920, sh > 0 ? sh : 1080);
                    opts.WindowState = WindowState.Fullscreen;
                    _r.Fullscreen = true;
                    break;
            }

            _window = Window.Create(opts);
            _window.Load += OnLoad;
            _window.Render += OnRender;
            _window.FramebufferResize += s => { _width = s.X; _height = s.Y; _gl?.Viewport(0, 0, (uint)s.X, (uint)s.Y); };
            _window.Run();
            foreach (var s in _scenes) s.Dispose();
            _window.Dispose();
        }

        private void OnLoad()
        {
            var window = _window!;
            _gl = window.CreateOpenGL();
            _r.Renderer = _gl.GetStringS(StringName.Renderer) ?? "";
            _r.GlVersion = _gl.GetStringS(StringName.Version) ?? "";
            var fb = window.FramebufferSize;
            _width = fb.X; _height = fb.Y;
            _r.Width = _width; _r.Height = _height;

            var input = window.CreateInput();
            foreach (var kb in input.Keyboards)
                kb.KeyDown += (_, key, _) => { if (key == Key.Escape) { _r.Aborted = true; window.Close(); } };

            foreach (var id in _o.Scenes)
            {
                IScene? s = id switch
                {
                    "raymarch" => new RaymarchScene(),
                    "instanced" => new InstancedScene(),
                    "cpu" => new CpuBoundScene(),
                    _ => null,
                };
                if (s == null) continue;
                s.Init(_gl);
                _scenes.Add(s);
            }
            NextScene();
        }

        private void NextScene()
        {
            if (_sceneIndex >= 0 && _sceneIndex < _scenes.Count)
            {
                var sc = _scenes[_sceneIndex];
                _r.Scenes.Add(FrameStats.Compute(sc.Id, sc.Name, _frameTimes));
            }
            _sceneIndex++;
            _frameTimes.Clear();
            _measuring = false;
            if (_sceneIndex >= _scenes.Count)
            {
                _r.Success = !_r.Aborted && _r.Scenes.Count > 0;
                _window!.Close();
                return;
            }
            _sceneClock.Restart();
            _frameClock.Restart();
        }

        private void OnRender(double _)
        {
            if (_gl == null || _sceneIndex < 0 || _sceneIndex >= _scenes.Count) return;
            try
            {
                double frameMs = _frameClock.Elapsed.TotalMilliseconds;
                _frameClock.Restart();

                double t = _sceneClock.Elapsed.TotalSeconds;
                if (!_measuring && t >= _o.WarmupSeconds) { _measuring = true; }
                else if (_measuring) _frameTimes.Add(frameMs);

                var scene = _scenes[_sceneIndex];
                _gl.Viewport(0, 0, (uint)_width, (uint)_height);
                scene.Render(_gl, (float)t, _width, _height);
                DrawProgress(t);

                if (t >= _o.WarmupSeconds + _o.SecondsPerScene) NextScene();
            }
            catch (Exception ex)
            {
                _r.Error = ex.ToString();
                _r.Success = false;
                _window!.Close();
            }
        }

        /// <summary>Полоска прогресса внизу экрана (через scissor — без шейдеров).</summary>
        private void DrawProgress(double t)
        {
            var gl = _gl!;
            double total = _o.WarmupSeconds + _o.SecondsPerScene;
            double sceneFrac = Math.Clamp(t / total, 0, 1);
            double overall = (_sceneIndex + sceneFrac) / Math.Max(1, _scenes.Count);
            int barH = Math.Max(4, _height / 180);
            gl.Enable(EnableCap.ScissorTest);
            gl.Scissor(0, 0, (uint)_width, (uint)barH);
            gl.ClearColor(0.1f, 0.1f, 0.12f, 1f);
            gl.Clear(ClearBufferMask.ColorBufferBit);
            gl.Scissor(0, 0, (uint)Math.Max(1, _width * overall), (uint)barH);
            if (_measuring) gl.ClearColor(0.0f, 0.47f, 0.84f, 1f);
            else gl.ClearColor(0.9f, 0.6f, 0.1f, 1f); // прогрев — оранжевый
            gl.Clear(ClearBufferMask.ColorBufferBit);
            gl.Disable(EnableCap.ScissorTest);
        }
    }

    // ---------------------------------------------------------------- utils

    private static uint CompileProgram(GL gl, string vs, string fs)
    {
        uint v = Compile(gl, ShaderType.VertexShader, vs);
        uint f = Compile(gl, ShaderType.FragmentShader, fs);
        uint p = gl.CreateProgram();
        gl.AttachShader(p, v);
        gl.AttachShader(p, f);
        gl.LinkProgram(p);
        gl.GetProgram(p, ProgramPropertyARB.LinkStatus, out int ok);
        if (ok == 0) throw new InvalidOperationException("Ошибка линковки шейдера: " + gl.GetProgramInfoLog(p));
        gl.DeleteShader(v);
        gl.DeleteShader(f);
        return p;
    }

    private static uint Compile(GL gl, ShaderType type, string src)
    {
        uint s = gl.CreateShader(type);
        gl.ShaderSource(s, src);
        gl.CompileShader(s);
        gl.GetShader(s, ShaderParameterName.CompileStatus, out int ok);
        if (ok == 0) throw new InvalidOperationException($"Ошибка компиляции {type}: " + gl.GetShaderInfoLog(s));
        return s;
    }

    private static unsafe void SetMatrix(GL gl, uint prog, string name, Matrix4x4 m)
    {
        int loc = gl.GetUniformLocation(prog, name);
        gl.UniformMatrix4(loc, 1, false, (float*)&m);
    }

    /// <summary>Куб: 36 вершин × (позиция + нормаль).</summary>
    private static float[] CubeVertices()
    {
        var v = new List<float>(36 * 6);
        void Face(Vector3 n, Vector3 u, Vector3 w)
        {
            Vector3 c = n * 0.5f;
            Vector3[] q = { c - u * 0.5f - w * 0.5f, c + u * 0.5f - w * 0.5f, c + u * 0.5f + w * 0.5f, c - u * 0.5f + w * 0.5f };
            foreach (int i in new[] { 0, 1, 2, 0, 2, 3 })
            {
                v.Add(q[i].X); v.Add(q[i].Y); v.Add(q[i].Z);
                v.Add(n.X); v.Add(n.Y); v.Add(n.Z);
            }
        }
        Face(Vector3.UnitX, -Vector3.UnitZ, Vector3.UnitY);
        Face(-Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY);
        Face(Vector3.UnitY, Vector3.UnitX, -Vector3.UnitZ);
        Face(-Vector3.UnitY, Vector3.UnitX, Vector3.UnitZ);
        Face(Vector3.UnitZ, Vector3.UnitX, Vector3.UnitY);
        Face(-Vector3.UnitZ, -Vector3.UnitX, Vector3.UnitY);
        return v.ToArray();
    }

    private static unsafe (uint vao, uint vbo) CreateCube(GL gl)
    {
        uint vao = gl.GenVertexArray();
        gl.BindVertexArray(vao);
        uint vbo = gl.GenBuffer();
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, vbo);
        var data = CubeVertices();
        gl.BufferData<float>(BufferTargetARB.ArrayBuffer, data, BufferUsageARB.StaticDraw);
        gl.EnableVertexAttribArray(0);
        gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 6 * sizeof(float), (void*)0);
        gl.EnableVertexAttribArray(1);
        gl.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, 6 * sizeof(float), (void*)(3 * sizeof(float)));
        return (vao, vbo);
    }

    private static Matrix4x4 ViewProj(Vector3 eye, Vector3 target, int w, int h, out Vector3 cam)
    {
        cam = eye;
        var view = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY);
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3f, Math.Max(1, w) / (float)Math.Max(1, h), 0.1f, 600f);
        return view * proj;
    }

    // ---------------------------------------------------------------- scenes

    private sealed class RaymarchScene : IScene
    {
        private uint _prog, _vao;
        public string Id => "raymarch";
        public string Name => "Шейдеры и освещение";

        public void Init(GL gl)
        {
            _prog = CompileProgram(gl, Shaders.FullscreenVs, Shaders.RaymarchFs);
            _vao = gl.GenVertexArray();
        }

        public void Render(GL gl, float time, int w, int h)
        {
            gl.Disable(EnableCap.DepthTest);
            gl.UseProgram(_prog);
            gl.Uniform1(gl.GetUniformLocation(_prog, "uTime"), time);
            gl.Uniform2(gl.GetUniformLocation(_prog, "uRes"), (float)w, (float)h);
            gl.BindVertexArray(_vao);
            gl.DrawArrays(PrimitiveType.Triangles, 0, 3);
        }

        public void Dispose() { }
    }

    private sealed class InstancedScene : IScene
    {
        private const int Side = 400; // 160 000 кубов
        private uint _prog, _vao;
        public string Id => "instanced";
        public string Name => "Геометрия (160 тыс. объектов)";

        public void Init(GL gl)
        {
            _prog = CompileProgram(gl, Shaders.InstancedVs, Shaders.LitFs);
            (_vao, _) = CreateCube(gl);
        }

        public void Render(GL gl, float time, int w, int h)
        {
            gl.Enable(EnableCap.DepthTest);
            gl.ClearColor(0.05f, 0.07f, 0.12f, 1f);
            gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
            gl.UseProgram(_prog);
            var eye = new Vector3(MathF.Sin(time * 0.1f) * 140f, 45f + MathF.Sin(time * 0.2f) * 15f, MathF.Cos(time * 0.1f) * 140f);
            SetMatrix(gl, _prog, "uViewProj", ViewProj(eye, Vector3.Zero, w, h, out var cam));
            gl.Uniform3(gl.GetUniformLocation(_prog, "uCam"), cam.X, cam.Y, cam.Z);
            gl.Uniform1(gl.GetUniformLocation(_prog, "uTime"), time);
            gl.Uniform1(gl.GetUniformLocation(_prog, "uSide"), Side);
            gl.BindVertexArray(_vao);
            gl.DrawArraysInstanced(PrimitiveType.Triangles, 0, 36, Side * Side);
        }

        public void Dispose() { }
    }

    /// <summary>
    /// Сцена, упирающаяся в процессор, как многие игры на 4-ядерных CPU:
    /// физика частиц во всех потоках + тысячи отдельных draw call.
    /// </summary>
    private sealed class CpuBoundScene : IScene
    {
        private const int Particles = 60_000;
        private const int Objects = 4_000;
        private uint _particleProg, _objectProg, _vao, _instVbo;
        private readonly float[] _pos = new float[Particles * 4];
        private readonly float[] _vel = new float[Particles * 3];
        private readonly Vector4[] _objects = new Vector4[Objects];
        private readonly Vector3[] _objColors = new Vector3[Objects];
        private float _lastTime;

        public string Id => "cpu";
        public string Name => "Процессор: физика + draw calls";

        public unsafe void Init(GL gl)
        {
            _particleProg = CompileProgram(gl, Shaders.ParticleVs, Shaders.LitFs);
            _objectProg = CompileProgram(gl, Shaders.ObjectVs, Shaders.LitFs);
            (_vao, _) = CreateCube(gl);

            var rng = new Random(42);
            for (int i = 0; i < Particles; i++)
            {
                _pos[i * 4 + 0] = (float)(rng.NextDouble() * 80 - 40);
                _pos[i * 4 + 1] = (float)(rng.NextDouble() * 40);
                _pos[i * 4 + 2] = (float)(rng.NextDouble() * 80 - 40);
                _pos[i * 4 + 3] = (float)rng.NextDouble();
            }
            for (int i = 0; i < Objects; i++)
            {
                float a = i * 0.0157f;
                float r = 50 + (i % 40) * 1.5f;
                _objects[i] = new Vector4(MathF.Cos(a) * r, (i % 7) * 1.2f - 2, MathF.Sin(a) * r, 0.6f + (i % 5) * 0.15f);
                _objColors[i] = new Vector3((i % 3) / 2f, (i % 5) / 4f, (i % 7) / 6f);
            }

            gl.BindVertexArray(_vao);
            _instVbo = gl.GenBuffer();
            gl.BindBuffer(BufferTargetARB.ArrayBuffer, _instVbo);
            gl.BufferData<float>(BufferTargetARB.ArrayBuffer, _pos, BufferUsageARB.StreamDraw);
            gl.EnableVertexAttribArray(2);
            gl.VertexAttribPointer(2, 4, VertexAttribPointerType.Float, false, 4 * sizeof(float), (void*)0);
            gl.VertexAttribDivisor(2, 1);
        }

        private void Simulate(float time, float dt)
        {
            dt = Math.Clamp(dt, 0.001f, 0.05f);
            int threads = Environment.ProcessorCount;
            int chunk = (Particles + threads - 1) / threads;
            Parallel.For(0, threads, t =>
            {
                int start = t * chunk, end = Math.Min(Particles, start + chunk);
                for (int i = start; i < end; i++)
                {
                    int p = i * 4, v = i * 3;
                    float x = _pos[p], y = _pos[p + 1], z = _pos[p + 2];
                    // «Вихревое» поле: несколько октав синусов (≈ шум)
                    float fx = 0, fy = 0, fz = 0, amp = 1, freq = 0.05f;
                    for (int o = 0; o < 4; o++)
                    {
                        fx += MathF.Sin(y * freq + time) * MathF.Cos(z * freq * 1.3f) * amp;
                        fy += MathF.Sin(z * freq + time * 0.7f) * MathF.Cos(x * freq * 1.1f) * amp;
                        fz += MathF.Sin(x * freq + time * 1.3f) * MathF.Cos(y * freq * 0.9f) * amp;
                        amp *= 0.5f; freq *= 2.1f;
                    }
                    float dx = -x, dz = -z, dy = 15 - y;
                    float inv = 1f / MathF.Sqrt(dx * dx + dy * dy + dz * dz + 1f);
                    _vel[v] = (_vel[v] + (fx * 8 + dx * inv * 4) * dt) * 0.98f;
                    _vel[v + 1] = (_vel[v + 1] + (fy * 8 + dy * inv * 4) * dt) * 0.98f;
                    _vel[v + 2] = (_vel[v + 2] + (fz * 8 + dz * inv * 4) * dt) * 0.98f;
                    _pos[p] = x + _vel[v] * dt * 10;
                    _pos[p + 1] = y + _vel[v + 1] * dt * 10;
                    _pos[p + 2] = z + _vel[v + 2] * dt * 10;
                }
            });
        }

        public void Render(GL gl, float time, int w, int h)
        {
            Simulate(time, time - _lastTime);
            _lastTime = time;

            gl.Enable(EnableCap.DepthTest);
            gl.ClearColor(0.03f, 0.04f, 0.08f, 1f);
            gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);

            var eye = new Vector3(MathF.Sin(time * 0.15f) * 90f, 35f, MathF.Cos(time * 0.15f) * 90f);
            var vp = ViewProj(eye, new Vector3(0, 10, 0), w, h, out var cam);

            // Частицы — один инстанс-вызов, но с загрузкой буфера каждый кадр
            gl.UseProgram(_particleProg);
            SetMatrix(gl, _particleProg, "uViewProj", vp);
            gl.Uniform3(gl.GetUniformLocation(_particleProg, "uCam"), cam.X, cam.Y, cam.Z);
            gl.Uniform1(gl.GetUniformLocation(_particleProg, "uTime"), time);
            gl.BindVertexArray(_vao);
            gl.BindBuffer(BufferTargetARB.ArrayBuffer, _instVbo);
            gl.BufferData<float>(BufferTargetARB.ArrayBuffer, _pos, BufferUsageARB.StreamDraw); // orphaning
            gl.EnableVertexAttribArray(2);
            gl.DrawArraysInstanced(PrimitiveType.Triangles, 0, 36, Particles);

            // Объекты — по вызову на каждый (как отдельные предметы в игровом мире)
            gl.DisableVertexAttribArray(2);
            gl.VertexAttrib4(2, 0f, 0f, 0f, 0f);
            gl.UseProgram(_objectProg);
            SetMatrix(gl, _objectProg, "uViewProj", vp);
            gl.Uniform3(gl.GetUniformLocation(_objectProg, "uCam"), cam.X, cam.Y, cam.Z);
            gl.Uniform1(gl.GetUniformLocation(_objectProg, "uTime"), time);
            int locObj = gl.GetUniformLocation(_objectProg, "uObj");
            int locCol = gl.GetUniformLocation(_objectProg, "uColor");
            for (int i = 0; i < Objects; i++)
            {
                var o = _objects[i];
                float bob = MathF.Sin(time * 2 + i) * 0.5f;
                gl.Uniform4(locObj, o.X, o.Y + bob, o.Z, o.W);
                var c = _objColors[i];
                gl.Uniform3(locCol, c.X, c.Y, c.Z);
                gl.DrawArrays(PrimitiveType.Triangles, 0, 36);
            }
        }

        public void Dispose() { }
    }
}
