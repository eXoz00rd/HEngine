using System.Numerics;
using HEngine.Rendering.Configuration;
using HEngine.Core.Rendering.Contracts;
using HEngine.Rendering.Contracts;
using HEngine.Rendering.Factories;
using HEngine.Rendering.Logging;
using Microsoft.Extensions.Logging;

namespace HEngine.Rendering.Managers;

public class RenderManager : IRenderManagerContext
{
    private readonly RenderingSettings _renderingSettings;
    private readonly IRenderContextFactory _contextFactory;
    private readonly ILogger<RenderManager> _logger;
    private readonly IRenderer _renderer;
    private ICamera? _activeCamera;
    private bool _disposed;
    private IRenderContext? _renderContext;

    public RenderManager(IRenderer renderer, IRenderContextFactory contextFactory, RenderingSettings renderingSettings,
        ILogger<RenderManager> logger)
    {
        _renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));
        _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
        _renderingSettings = renderingSettings ?? throw new ArgumentNullException(nameof(renderingSettings));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public bool ShouldClose => _renderer?.ShouldClose ?? false;
    public bool CanRender => IsInitialized && !_disposed;
    public bool IsInitialized { get; private set; }

    public void Initialize(int width, int height, string title)
    {
        ObjectDisposedException.ThrowIf(_disposed, nameof(RenderManager));

        if (IsInitialized)
        {
            _logger.LogWarning("RenderManager already initialized");
            return;
        }

        try
        {
            if (_logger.IsEnabled(LogLevel.Information))
                _logger.LogInformation(RenderLogEvents.InitializeStart,
                    "Initializing RenderManager with {Width}x{Height} '{Title}'", width, height, title);

            _renderer.Initialize(width, height, title);

            _renderContext = _contextFactory.Create();

            var w = width <= 0 ? 1 : width;
            var h = height <= 0 ? 1 : height;
            var aspect = h == 0 ? 1.0f : (float)w / h;

            var renderCfg = _renderingSettings;
            _renderContext.ClearColor = renderCfg.ClearColor;
            _renderContext.ViewMatrix = Matrix4x4.Identity;

            Matrix4x4 projection;
            if (renderCfg.ProjectionMode == ProjectionMode.Orthographic)
            {
                projection = Matrix4x4.CreateOrthographicOffCenter(0, w, h, 0, renderCfg.NearPlane, renderCfg.FarPlane);
            }
            else
            {
                var fov = Math.Clamp(renderCfg.FieldOfView, 0.01f, MathF.PI - 0.01f);
                var nearP = Math.Max(0.0001f, renderCfg.NearPlane);
                var farP = Math.Max(nearP + 0.001f, renderCfg.FarPlane);
                projection = Matrix4x4.CreatePerspectiveFieldOfView(fov, aspect, nearP, farP);
            }

            _renderContext.ProjectionMatrix = projection;

            IsInitialized = true;
            _logger.LogInformation(RenderLogEvents.InitializeSuccess,
                "RenderManager initialized successfully with Aspect={Aspect} Mode={Mode}", aspect,
                renderCfg.ProjectionMode);
        }
        catch (Exception ex)
        {
            _logger.LogError(RenderLogEvents.InitializeFailure, ex, "Failed to initialize RenderManager");
            IsInitialized = false;
            throw;
        }
    }

    public void UpdateInput()
    {
        if (!CanRender) return;

        try
        {
            _logger.LogDebug(RenderLogEvents.PollEvents, "Polling events");
            _renderer.PollEvents();
        }
        catch (Exception ex)
        {
            _logger.LogError(RenderLogEvents.PollEvents, ex, "Error during input update");
        }
    }

    public bool BeginRender()
    {
        if (!CanRender) return false;

        try
        {
            if (_logger.IsEnabled(LogLevel.Debug))
                _logger.LogDebug(RenderLogEvents.BeginRender, "BeginRender");
            if (_logger.IsEnabled(LogLevel.Debug))
                _logger.LogDebug(RenderLogEvents.BeginFrame, "BeginFrame");
            
            if (_renderContext == null || !_renderer.BeginFrame()) return false;

            if (_activeCamera != null)
            {
                _renderContext.ViewMatrix = _activeCamera.ViewMatrix;
                _renderContext.ProjectionMatrix = _activeCamera.ProjectionMatrix;
            }

            var color = _renderContext.ClearColor;

            if (_logger.IsEnabled(LogLevel.Debug))
                _logger.LogDebug(RenderLogEvents.Clear, "Clear with color {Color}", color);

            _renderer.Clear(color);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(RenderLogEvents.BeginRender, ex, "Error during begin render");
            throw;
        }
    }

    public void EndRender()
    {
        if (!CanRender) return;

        try
        {
            _logger.LogDebug(RenderLogEvents.EndRender, "EndRender");

            _logger.LogDebug(RenderLogEvents.EndFrame, "EndFrame");
            _renderer.EndFrame();

            _logger.LogDebug(RenderLogEvents.Present, "Present");
            _renderer.Present();
        }
        catch (Exception ex)
        {
            _logger.LogError(RenderLogEvents.EndRender, ex, "Error during end render");
        }
    }

    public void Clear(Vector4 clearColor)
    {
        if (!CanRender) return;

        try
        {
            _logger.LogDebug(RenderLogEvents.Clear, "Clear with color {Color}", clearColor);
            _renderer.Clear(clearColor);
        }
        catch (Exception ex)
        {
            _logger.LogError(RenderLogEvents.Clear, ex, "Error during clear");
        }
    }

    public void Present()
    {
        if (!CanRender) return;

        try
        {
            _logger.LogDebug(RenderLogEvents.Present, "Present");
            _renderer.Present();
        }
        catch (Exception ex)
        {
            _logger.LogError(RenderLogEvents.Present, ex, "Error during present");
        }
    }

    public IRenderContext GetRenderContext()
    {
        if (IsInitialized && !_disposed && _renderContext != null) return _renderContext;

        _logger.LogWarning("RenderManager not initialized or disposed - GetRenderContext is unavailable");
        throw new InvalidOperationException(
            "RenderContext is not available. Ensure RenderManager is initialized and not disposed.");
    }

    public bool TryGetRenderContext(out IRenderContext context)
    {
        if (IsInitialized && !_disposed && _renderContext != null)
        {
            context = _renderContext;
            return true;
        }

        context = null!;
        return false;
    }

    public void SetActiveCamera(ICamera camera)
    {
        ObjectDisposedException.ThrowIf(_disposed, nameof(RenderManager));
        ArgumentNullException.ThrowIfNull(camera);
        _activeCamera = camera;
    }

    public bool TryGetActiveCamera(out ICamera camera)
    {
        if (IsInitialized && !_disposed && _activeCamera != null)
        {
            camera = _activeCamera;
            return true;
        }

        camera = null!;
        return false;
    }

    public void Dispose()
    {
        if (_disposed) return;

        _logger.LogInformation(RenderLogEvents.Dispose, "Disposing RenderManager");

        _renderContext = null;
        _renderer?.Dispose();
        IsInitialized = false;
        _disposed = true;
    }
}