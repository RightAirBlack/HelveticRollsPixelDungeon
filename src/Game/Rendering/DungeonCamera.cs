using Godot;

namespace HelveticRollsPixelDungeon.Rendering;

/// <summary>
/// 地牢像素相机使用整数缩放，移动端与桌面端分别设置初始倍率。
/// </summary>
public partial class DungeonCamera : Camera2D
{
    private Vector2 _smoothPos;
    private Vector2 _targetPos;
    private bool _followHero = true;
    private bool _hasTarget;
    private float _zoomLevel = 3.0f;

    public float MinZoom { get; set; } = 2.0f;
    public float MaxZoom { get; set; } = 6.0f;
    public float FollowSpeed { get; set; } = 14.0f;

    public override void _Ready()
    {
        Enabled = true;
        if (GamePlatform.IsAndroid) _zoomLevel = 5f;
        Zoom = new Vector2(_zoomLevel, _zoomLevel);
    }

    public void SnapToWorld(Vector2 worldPos)
    {
        _followHero = true;
        _hasTarget = true;
        _targetPos = worldPos;
        _smoothPos = worldPos;
        Position = RoundPixel(worldPos);
    }

    public void FocusHero(Vector2 worldPos)
    {
        _targetPos = worldPos;
        _hasTarget = true;
        _followHero = true;
    }

    public void UpdateHeroPosition(Vector2 worldPos)
    {
        _targetPos = worldPos;
        _hasTarget = true;
        _followHero = true;
    }

    public void PanByScreenDelta(Vector2 screenDelta)
    {
        _followHero = false;
        _smoothPos -= screenDelta / Zoom;
        Position = RoundPixel(_smoothPos);
    }

    public void AdjustZoom(float step)
    {
        float dir = Mathf.Sign(step);
        if (Mathf.IsZeroApprox(dir)) return;
        _zoomLevel = Mathf.Clamp(Mathf.Round(_zoomLevel + dir), MinZoom, MaxZoom);
        Zoom = new Vector2(_zoomLevel, _zoomLevel);
    }

    public override void _Process(double delta)
    {
        if (!_followHero || !_hasTarget) return;
        float t = 1f - Mathf.Exp(-FollowSpeed * (float)delta);
        _smoothPos = _smoothPos.Lerp(_targetPos, t);
        Position = RoundPixel(_smoothPos);
    }

    private static Vector2 RoundPixel(Vector2 p) => new(Mathf.Round(p.X), Mathf.Round(p.Y));
}
