using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.Direct3DCompiler;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace PCDoctorPro.Benchmarks.GPU;

/// <summary>DXGI adapter enumeration with software-adapter detection.</summary>
public static class GpuDeviceProbe
{
    public sealed record AdapterChoice(int Index, string Description, ulong DedicatedBytes, bool IsSoftware);

    public static AdapterChoice? PickAdapter(ILogger log, int preferIndex)
    {
        try
        {
            using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
            var adapters = new List<AdapterChoice>();
            for (var i = 0; ; i++)
            {
                try
                {
                    var result = factory.EnumAdapters1(i, out IDXGIAdapter1? adapter);
                    if (result.Failure || adapter is null) break;
                    using (adapter)
                    {
                        var desc = adapter.Description;
                        var text = desc.Description ?? $"Adapter {i}";
                        var software = text.Contains("Basic Render", StringComparison.OrdinalIgnoreCase)
                            || text.Contains("WARP", StringComparison.OrdinalIgnoreCase)
                            || text.Contains("Microsoft", StringComparison.OrdinalIgnoreCase)
                            || adapter.Description.Flags.HasFlag(AdapterFlags.Software);
                        adapters.Add(new AdapterChoice(i, text, desc.DedicatedVideoMemory, software));
                    }
                }
                catch { break; }
            }
            log.LogInformation("DXGI adapters: {Adapters}",
                string.Join("; ", adapters.Select(a => $"[{a.Index}] {a.Description} (sw={a.IsSoftware})")));
            var preferred = adapters.FirstOrDefault(a => a.Index == preferIndex && !a.IsSoftware)
                ?? adapters.FirstOrDefault(a => !a.IsSoftware);
            return preferred;
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "DXGI enumeration failed");
            return null;
        }
    }
}

/// <summary>Minimal offscreen D3D11 renderer for benchmarking. No window required.</summary>
public sealed class D3D11OffscreenRenderer : IDisposable
{
    private readonly ILogger _log;
    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _context;
    private readonly ID3D11Texture2D _target;
    private readonly ID3D11RenderTargetView _rtv;
    private readonly ID3D11Texture2D _staging;
    private readonly ID3D11VertexShader _vs;
    private readonly ID3D11PixelShader _ps;
    private readonly ID3D11InputLayout _layout;
    private readonly ID3D11Buffer _constantBuffer;
    private bool _disposed;

    public string AdapterDescription { get; }
    public string FeatureLevel { get; }

    private const string VsSource = @"
cbuffer Frame : register(b0) { float angle; float aspect; };
struct VSIn { float3 pos : POSITION; float4 col : COLOR; };
struct VSOut { float4 pos : SV_Position; float4 col : COLOR; };
VSOut VSMain(VSIn i) {
  VSOut o;
  float c = cos(angle), s = sin(angle);
  float2 p = float2(i.pos.x * c - i.pos.y * s, i.pos.x * s + i.pos.y * c);
  // Simple directional shading factor.
  float shade = 0.65 + 0.35 * (i.pos.x * 0.5 + 0.5);
  o.pos = float4(p.x / aspect, p.y, i.pos.z, 1.0);
  o.col = i.col * shade;
  return o;
}";

    private const string PsSource = @"
struct PSIn { float4 pos : SV_Position; float4 col : COLOR; };
float4 PSMain(PSIn i) : SV_Target { return i.col; }";

    public D3D11OffscreenRenderer(int width, int height, ILogger log)
    {
        _log = log;
        width = Math.Clamp(width, 320, 7680);
        height = Math.Clamp(height, 240, 4320);

        var flags = DeviceCreationFlags.BgraSupport;
#if DEBUG
        // Debug layer only when available; failure falls back silently.
#endif
        var levels = new[] { Vortice.Direct3D.FeatureLevel.Level_11_1, Vortice.Direct3D.FeatureLevel.Level_11_0 };
        Result createResult;
        ID3D11Device? device = null;
        ID3D11DeviceContext? context = null;
        Vortice.Direct3D.FeatureLevel obtained = default;
        try
        {
            createResult = D3D11.D3D11CreateDevice(null, DriverType.Hardware, flags, levels,
                out device, out obtained, out context);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Direct3D 11 device creation failed: {ex.Message}", ex);
        }
        if (createResult.Failure || device is null || context is null)
            throw new InvalidOperationException($"Direct3D 11 device creation failed: {createResult.Description}");
        _device = device;
        _context = context;
        FeatureLevel = obtained.ToString();

        using var dxgiDevice = _device.QueryInterface<IDXGIDevice>();
        using var adapter = dxgiDevice.Adapter;
        var desc = adapter.Description;
        AdapterDescription = desc.Description ?? "Unknown adapter";
        if (AdapterDescription.Contains("Basic Render", StringComparison.OrdinalIgnoreCase)
            || AdapterDescription.Contains("WARP", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Software adapter '{AdapterDescription}' cannot be used for GPU testing.");

        _target = _device.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.R8G8B8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.RenderTarget,
            CPUAccessFlags = CpuAccessFlags.None,
            MiscFlags = ResourceMiscFlags.None,
        });
        _rtv = _device.CreateRenderTargetView(_target);
        _staging = _device.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.R8G8B8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Staging,
            BindFlags = BindFlags.None,
            CPUAccessFlags = CpuAccessFlags.Read,
            MiscFlags = ResourceMiscFlags.None,
        });

        using var vsBlob = Compiler.Compile(VsSource, "VSMain", "vs_4_0");
        using var psBlob = Compiler.Compile(PsSource, "PSMain", "ps_4_0");
        _vs = _device.CreateVertexShader(vsBlob);
        _ps = _device.CreatePixelShader(psBlob);
        _layout = _device.CreateInputLayout(
        [
            new InputElementDescription("POSITION", 0, Format.R32G32B32_Float, 0),
            new InputElementDescription("COLOR", 0, Format.R32G32B32A32_Float, 12),
        ], vsBlob);
        _constantBuffer = _device.CreateBuffer(new BufferDescription
        {
            ByteWidth = 16,
            BindFlags = BindFlags.ConstantBuffer,
            Usage = ResourceUsage.Dynamic,
            CPUAccessFlags = CpuAccessFlags.Write,
        });

        _context.RSSetViewport(new Viewport(0, 0, width, height));
        _context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        _context.IASetInputLayout(_layout);
        _context.VSSetShader(_vs);
        _context.VSSetConstantBuffer(0, _constantBuffer);
        _context.PSSetShader(_ps);
        _context.OMSetRenderTargets(_rtv);
    }

    /// <summary>Renders for the given duration; calls onFrame with each frame time in ms.</summary>
    public (double avgFps, long frames) RenderLoop(GpuScene scene, TimeSpan duration, Action<double>? onFrame, CancellationToken ct)
    {
        var vertexBytes = new byte[scene.Vertices.Length * sizeof(float)];
        Buffer.BlockCopy(scene.Vertices, 0, vertexBytes, 0, vertexBytes.Length);
        using var vb = _device.CreateBuffer(vertexBytes, new BufferDescription
        {
            ByteWidth = (uint)vertexBytes.Length,
            BindFlags = BindFlags.VertexBuffer,
            Usage = ResourceUsage.Default,
        });
        var indexBytes = new byte[scene.Indices.Length * sizeof(int)];
        Buffer.BlockCopy(scene.Indices, 0, indexBytes, 0, indexBytes.Length);
        using var ib = _device.CreateBuffer(indexBytes, new BufferDescription
        {
            ByteWidth = (uint)indexBytes.Length,
            BindFlags = BindFlags.IndexBuffer,
            Usage = ResourceUsage.Default,
        });

        _context.IASetVertexBuffers(0, new VertexBufferView(vb, 7 * sizeof(float), 0));
        _context.IASetIndexBuffer(ib, Format.R32_UInt, 0);

        var aspect = 16f / 9f;
        var deadline = DateTime.UtcNow + duration;
        var angle = 0f;
        long frames = 0;
        var totalMs = 0.0;
        var frameCount = 0;
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            angle += 0.02f;
            UpdateConstants(angle, aspect);
            _context.ClearRenderTargetView(_rtv, new Color4(0.02f, 0.03f, 0.07f, 1.0f));
            var sw = System.Diagnostics.Stopwatch.StartNew();
            _context.DrawIndexed((uint)scene.Indices.Length, 0, 0);
            // Force GPU completion: copy to staging and map (blocks until done).
            _context.CopyResource(_staging, _target);
            var data = _context.Map(_staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
            _context.Unmap(_staging, 0);
            GC.KeepAlive(data);
            sw.Stop();
            var ms = sw.Elapsed.TotalMilliseconds;
            totalMs += ms;
            frameCount++;
            frames++;
            onFrame?.Invoke(ms);
        }
        return (frameCount > 0 ? 1000.0 / (totalMs / frameCount) : 0, frames);
    }

    private void UpdateConstants(float angle, float aspect)
    {
        var mapped = _context.Map(_constantBuffer, 0, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None);
        try
        {
            unsafe
            {
                var ptr = (float*)mapped.DataPointer.ToPointer();
                ptr[0] = angle;
                ptr[1] = aspect;
                ptr[2] = 0;
                ptr[3] = 0;
            }
        }
        finally
        {
            _context.Unmap(_constantBuffer, 0);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _context.ClearState(); _context.Flush(); } catch { /* Best-effort cleanup path: must never throw. */ }
        _constantBuffer.Dispose();
        _layout.Dispose();
        _vs.Dispose();
        _ps.Dispose();
        _staging.Dispose();
        _rtv.Dispose();
        _target.Dispose();
        _context.Dispose();
        _device.Dispose();
    }
}
