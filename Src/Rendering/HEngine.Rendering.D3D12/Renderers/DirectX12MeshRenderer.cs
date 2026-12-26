using System.Numerics;
using System.Runtime.InteropServices;
using HEngine.Core.Rendering.Contracts;
using HEngine.Core.Rendering.Data;
using HEngine.Rendering.Data;
using HEngine.Rendering.Direct3D12.Resources;
using HEngine.Rendering.DirectX12;
using HEngine.Rendering.Enums;
using HEngine.Rendering.Managers;
using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;
using Silk.NET.DXGI;

namespace HEngine.Rendering.Renderers;

public sealed class DirectX12MeshRenderer : IDisposable
{
    private readonly D3D12 _d3d12 = D3D12.GetApi();
    private ComPtr<ID3D12Device> _device;
    private DirectX12CommandQueue? _commandQueue;
    private DirectX12MeshShaderManager? _shaderManager;
    private DirectX12MeshPipelineManager? _pipelineManager;
    private ShaderFileLoader? _shaderFileLoader;
    private FrameUploadBuffer? _uploadBuffer;
    private ShadowMapManager? _shadowMapManager;
    private bool _useShadows;
    private TextureManager? _textureManager;
    private ComPtr<ID3D12DescriptorHeap> _meshSrvHeap;
    private uint _srvIncrementSize;
    private const int MaxDrawCalls = 1024;
    private const int MaterialTextureSlotCount = 5;
    private readonly FrameDescriptorSlots _srvSlots = new(DirectX12CommandQueue.FrameCount, MaxDrawCalls, MaterialTextureSlotCount);
    private int _currentDrawCallIndex;
    private bool _disposed;
    private bool _gpuResourcesCreated;
    private bool _useHdrRenderTarget;

    public bool IsInitialized { get; private set; }
    public bool DepthTestEnabled { get; private set; } = true;
    public bool BackFaceCullingEnabled { get; private set; } = true;

    public Matrix4x4 LastMvp { get; private set; } = Matrix4x4.Identity;
    public int LastDrawVertexCount { get; private set; }
    public int LastDrawIndexCount { get; private set; }

    public void Initialize(object? device = null, ShadowMapManager? shadowMapManager = null, bool useShadows = false,
        TextureManager? textureManager = null)
    {
        _shadowMapManager = shadowMapManager;
        _useShadows = useShadows;
        _textureManager = textureManager;

        if (device is ComPtr<ID3D12Device> d3dDevice)
        {
            if (useShadows && shadowMapManager is null)
            {
                throw new InvalidOperationException(
                    "DirectX12MeshRenderer.Initialize was called with useShadows=true but no ShadowMapManager was " +
                    "provided; the USE_SHADOWS shader variant would compile but its shadow resources would never be bound.");
            }

            if (textureManager is null)
            {
                throw new InvalidOperationException(
                    "DirectX12MeshRenderer.Initialize was called with a real device but no TextureManager was " +
                    "provided; the USE_ALBEDO_MAP shader variant would compile but its diffuse texture slot would never be bound.");
            }

            _device = d3dDevice;

            var basePath = AppDomain.CurrentDomain.BaseDirectory;
            var shaderPath = Path.Combine(basePath, "Shaders");
            _shaderFileLoader = new ShaderFileLoader(shaderPath);

            var cachePath = Path.Combine(basePath, "ShaderCache");
            var diskCache = new ShaderDiskCache(cachePath);

            _shaderManager = new DirectX12MeshShaderManager(_shaderFileLoader, diskCache, null);
            var features = ShaderFeatureFlags.UseAlbedoMap;
            if (useShadows)
                features |= ShaderFeatureFlags.UseShadows;
            var variant = new ShaderVariant(features);
            _shaderManager.Initialize(variant);

            _pipelineManager = new DirectX12MeshPipelineManager();
            _pipelineManager.Initialize(_device, _shaderManager);

            CreateMeshSrvHeap();

            _gpuResourcesCreated = true;
        }
        else if (device is not null)
        {
            throw new ArgumentException("Device must be ComPtr<ID3D12Device>", nameof(device));
        }

        IsInitialized = true;
    }

    public void SetCommandQueue(DirectX12CommandQueue commandQueue)
    {
        _commandQueue = commandQueue;
    }

    public void SetDepthTest(bool enabled) => DepthTestEnabled = enabled;
    public void SetBackFaceCulling(bool enabled) => BackFaceCullingEnabled = enabled;

    public void DrawMesh(Matrix4x4 modelMatrix,
                         ReadOnlySpan<Vertex3D> vertices,
                         ReadOnlySpan<uint> indices,
                         IRenderContext context,
                         Material? material = null,
                         LightData[]? lights = null,
                         int diffuseTextureHandle = -1,
                         int normalTextureHandle = -1,
                         int metallicRoughnessTextureHandle = -1,
                         int emissiveTextureHandle = -1,
                         int aoTextureHandle = -1)
    {
        ArgumentNullException.ThrowIfNull(context);

        var view = context.ViewMatrix;
        var proj = context.ProjectionMatrix;
        LastMvp = modelMatrix * view * proj;
        LastDrawVertexCount = vertices.Length;
        LastDrawIndexCount = indices.Length;

        if (!IsInitialized)
            return;

        if (vertices.Length > MeshLimits.MaxVertices || indices.Length > MeshLimits.MaxIndices)
            throw new ArgumentException("Too many vertices or indices");

        // If GPU resources or command queue are not available (headless mode), stop after updating metadata
        if (!_gpuResourcesCreated || _commandQueue == null)
            return;

        Matrix4x4.Invert(modelMatrix, out var invWorld);
        var normalMatrix = Matrix4x4.Transpose(invWorld);

        _uploadBuffer ??= new FrameUploadBuffer(_device, _commandQueue);
        var sceneAddress = UploadSceneConstants(_uploadBuffer, modelMatrix, view, proj, normalMatrix);
        var materialAddress = UploadMaterialConstants(_uploadBuffer, material);
        var lightAddress = UploadLightConstants(_uploadBuffer, lights);
        var vertexAddress = _uploadBuffer.UploadGeometry(vertices);
        var indexAddress = _uploadBuffer.UploadGeometry(indices);

        var commandList = _commandQueue.CommandList;

        commandList.SetPipelineState(_useHdrRenderTarget ? _pipelineManager!.HdrPipelineState : _pipelineManager!.PipelineState);
        commandList.SetGraphicsRootSignature(_pipelineManager.RootSignature);
        commandList.SetGraphicsRootConstantBufferView(0, sceneAddress);
        commandList.SetGraphicsRootConstantBufferView(1, materialAddress);
        commandList.SetGraphicsRootConstantBufferView(2, lightAddress);

        var frameIndex = _commandQueue.CurrentFrameIndex;
        var materialSlotBase = _srvSlots.GetDrawSlot(frameIndex, _currentDrawCallIndex);

        var resolvedDiffuseHandle = diffuseTextureHandle >= 0 ? diffuseTextureHandle : _textureManager!.DefaultWhiteTexture;
        var resolvedNormalHandle = normalTextureHandle >= 0 ? normalTextureHandle : _textureManager!.DefaultNormalTexture;
        var resolvedMetallicRoughnessHandle = metallicRoughnessTextureHandle >= 0 ? metallicRoughnessTextureHandle : _textureManager!.DefaultBlackTexture;
        var resolvedEmissiveHandle = emissiveTextureHandle >= 0 ? emissiveTextureHandle : _textureManager!.DefaultBlackTexture;
        var resolvedAoHandle = aoTextureHandle >= 0 ? aoTextureHandle : _textureManager!.DefaultBlackTexture;

        _textureManager!.WriteSrvTo(resolvedDiffuseHandle, GetMeshSrvCpuHandle(materialSlotBase));
        _textureManager!.WriteSrvTo(resolvedNormalHandle, GetMeshSrvCpuHandle(materialSlotBase + 1));
        _textureManager!.WriteSrvTo(resolvedMetallicRoughnessHandle, GetMeshSrvCpuHandle(materialSlotBase + 2));
        _textureManager!.WriteSrvTo(resolvedEmissiveHandle, GetMeshSrvCpuHandle(materialSlotBase + 3));
        _textureManager!.WriteSrvTo(resolvedAoHandle, GetMeshSrvCpuHandle(materialSlotBase + 4));

        var meshSrvHeap = _meshSrvHeap;
        commandList.SetDescriptorHeaps(1, ref meshSrvHeap);
        commandList.SetGraphicsRootDescriptorTable(5, GetMeshSrvGpuHandle(materialSlotBase));

        if (_useShadows)
        {
            if (_shadowMapManager is { IsInitialized: true, HasShadowData: true })
            {
                var shadowAddress = UploadShadowConstants(_uploadBuffer, _shadowMapManager);
                var shadowMapSlot = _srvSlots.GetSharedSlot(frameIndex);
                _shadowMapManager.WriteSrvTo(GetMeshSrvCpuHandle(shadowMapSlot));
                commandList.SetGraphicsRootDescriptorTable(3, GetMeshSrvGpuHandle(shadowMapSlot));
                commandList.SetGraphicsRootConstantBufferView(4, shadowAddress);
            }
            else if (HasDirectionalLight(lights))
            {
                throw new InvalidOperationException(
                    "A directional light is present this frame and DirectX12MeshRenderer is compiled with the " +
                    "USE_SHADOWS variant, but ShadowMapManager has no shadow data bound yet. The shadow pass must " +
                    "run before the mesh pass whenever a directional light exists, or the pixel shader would read unbound t5/s1/b3.");
            }
        }

        commandList.IASetPrimitiveTopology(D3DPrimitiveTopology.D3DPrimitiveTopologyTrianglelist);

        var vertexBufferView = new VertexBufferView
        {
            BufferLocation = vertexAddress,
            StrideInBytes = Vertex3D.GetStride(),
            SizeInBytes = Vertex3D.GetStride() * (uint)vertices.Length
        };

        commandList.IASetVertexBuffers(0, 1, ref vertexBufferView);

        var indexBufferView = new IndexBufferView
        {
            BufferLocation = indexAddress,
            SizeInBytes = sizeof(uint) * (uint)indices.Length,
            Format = Format.FormatR32Uint
        };

        commandList.IASetIndexBuffer(ref indexBufferView);

        commandList.DrawIndexedInstanced((uint)indices.Length, 1, 0, 0, 0);

        _currentDrawCallIndex++;
        if (_currentDrawCallIndex >= MaxDrawCalls)
            throw new InvalidOperationException($"Exceeded maximum draw calls per frame ({MaxDrawCalls})");
    }

    public void BeginFrame(bool useHdrRenderTarget = false)
    {
        _currentDrawCallIndex = 0;
        _useHdrRenderTarget = useHdrRenderTarget;
    }

    private void CreateMeshSrvHeap()
    {
        _srvIncrementSize = _device.GetDescriptorHandleIncrementSize(DescriptorHeapType.CbvSrvUav);

        var heapDesc = new DescriptorHeapDesc
        {
            Type = DescriptorHeapType.CbvSrvUav,
            NumDescriptors = (uint)_srvSlots.TotalCount,
            Flags = DescriptorHeapFlags.ShaderVisible,
            NodeMask = 0
        };

        var result = _device.CreateDescriptorHeap(in heapDesc, out _meshSrvHeap);
        if (result < 0)
            throw new Exception($"Failed to create mesh SRV heap. HRESULT: {result:X8}");
    }

    private CpuDescriptorHandle GetMeshSrvCpuHandle(int slot)
    {
        var start = _meshSrvHeap.GetCPUDescriptorHandleForHeapStart();
        return new CpuDescriptorHandle(start.Ptr + (nuint)(slot * (int)_srvIncrementSize));
    }

    private GpuDescriptorHandle GetMeshSrvGpuHandle(int slot)
    {
        var start = _meshSrvHeap.GetGPUDescriptorHandleForHeapStart();
        return new GpuDescriptorHandle(start.Ptr + (ulong)(slot * (int)_srvIncrementSize));
    }

    private static ulong UploadSceneConstants(
        FrameUploadBuffer uploadBuffer, Matrix4x4 world, Matrix4x4 view, Matrix4x4 proj, Matrix4x4 normalMatrix)
    {
        var cameraPos = Vector3.Zero;
        if (Matrix4x4.Invert(view, out var invView))
            cameraPos = new Vector3(invView.M41, invView.M42, invView.M43);

        var constants = new PBRSceneConstants
        {
            World = world,
            View = view,
            Projection = proj,
            WorldViewProjection = world * view * proj,
            NormalMatrix = normalMatrix,
            CameraPosition = cameraPos,
            Pad0 = 0f
        };

        return uploadBuffer.UploadConstants(new ReadOnlySpan<PBRSceneConstants>(in constants));
    }

    private static ulong UploadMaterialConstants(FrameUploadBuffer uploadBuffer, Material? material)
    {
        var constants = material is not null
            ? MaterialConstantsSerializer.ToGpu(material)
            : MaterialConstantsSerializer.Default();

        return uploadBuffer.UploadConstants(new ReadOnlySpan<PBRMaterialConstants>(in constants));
    }

    private static bool HasDirectionalLight(LightData[]? lights)
    {
        if (lights is null) return false;

        foreach (var light in lights)
        {
            if (light.Type == LightType.Directional) return true;
        }

        return false;
    }

    private static ulong UploadShadowConstants(FrameUploadBuffer uploadBuffer, ShadowMapManager shadowMapManager)
    {
        var constants = shadowMapManager.ShadowConstants;
        return uploadBuffer.UploadConstants(new ReadOnlySpan<ShadowCbuffer>(in constants));
    }

    private static ulong UploadLightConstants(FrameUploadBuffer uploadBuffer, LightData[]? lights)
    {
        Span<byte> constants = stackalloc byte[PBRLightLayout.TotalSize];
        constants.Clear();

        var count = Math.Min(lights?.Length ?? 0, PBRLightLayout.MaxLights);

        if (lights != null)
        {
            for (var i = 0; i < count; i++)
            {
                var l = lights[i];
                var gpuLight = new PBRLightGpu
                {
                    Color = l.Color,
                    Intensity = l.Intensity,
                    Direction = l.Direction,
                    Range = l.Range,
                    Position = l.Position,
                    Type = (int)l.Type,
                    InnerConeAngle = l.InnerConeAngle,
                    OuterConeAngle = l.OuterConeAngle,
                    Pad = Vector2.Zero
                };
                MemoryMarshal.Write(constants[(i * PBRLightLayout.LightStructSize)..], in gpuLight);
            }
        }

        MemoryMarshal.Write(constants[PBRLightLayout.ActiveCountOffset..], in count);
        var ambient = new Vector3(0.03f, 0.03f, 0.03f);
        MemoryMarshal.Write(constants[PBRLightLayout.AmbientColorOffset..], in ambient);

        return uploadBuffer.UploadConstants<byte>(constants);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _meshSrvHeap.Dispose();
        _uploadBuffer?.Dispose();
        _pipelineManager?.Dispose();
        _shaderManager?.Dispose();
        _shaderFileLoader?.Dispose();
        _d3d12.Dispose();

        IsInitialized = false;
        _disposed = true;
    }
}