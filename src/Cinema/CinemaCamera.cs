using System;
using System.Numerics;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using SceneCamera = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Camera;

namespace AutoPalace.Cinema;

/// <summary>
/// Moves the picture and nothing else. The scene camera stands elsewhere only while the game prepares and draws the frame,
/// and what others read afterwards is the game's own view again: with the Legacy movement type VBM steers by it. The
/// camera's control angles, which the walkers steer by, are never written.
/// </summary>
public sealed unsafe class CinemaCamera : IDisposable
{
    private delegate void UpdateRender(SceneCamera* self);
    private delegate void Render(Manager* self);

    private Hook<UpdateRender>? prepare;
    private Hook<Render>? render;
    private Vector3 spot, look;
    private Vector3 ownSpot, ownLook;
    private bool moved, sameSums;
    private int frames, wrong;

    /// <summary>Whether the picture really followed, once enough frames went by to tell.</summary>
    public bool? Works { get; private set; }

    /// <summary>Whether what VBM reads still points where the controls do, as measured at the moment it reads it.</summary>
    public bool? KeepsDirection { get; private set; }

    /// <summary>False when the game's camera isn't there or can't be hooked.</summary>
    public bool Start(Vector3 at, Vector3 lookAt)
    {
        Place(at, lookAt);
        frames = wrong = 0;
        Works = KeepsDirection = null;
        moved = false;
        try
        {
            var active = Active();
            if (active == null) return false;
            prepare ??= Plugin.GameInterop.HookFromAddress<UpdateRender>((nint)active->VirtualTable->UpdateRender, Prepare);
            render ??= Plugin.GameInterop.HookFromAddress<Render>((nint)Manager.MemberFunctionPointers.Render, Drawn);
            render.Enable();
            prepare.Enable();
            return true;
        }
        catch (Exception e)
        {
            Plugin.Log.Warning(e, "The cinematic camera can't be used");
            Stop();
            return false;
        }
    }

    public void Stop()
    {
        prepare?.Disable();
        render?.Disable();
    }

    public void Place(Vector3 at, Vector3 lookAt) => (spot, look) = (at, lookAt);

    public void Dispose()
    {
        prepare?.Dispose();
        render?.Dispose();
    }

    private static SceneCamera* Active()
    {
        var manager = CameraManager.Instance();
        var camera = manager == null ? null : manager->GetActiveCamera();
        return camera == null ? null : &camera->SceneCamera;
    }

    private void Prepare(SceneCamera* self)
    {
        if (self != Active() || self->RenderCamera == null)
        {
            prepare!.Original(self);
            return;
        }
        (ownSpot, ownLook) = (self->Position, self->LookAtVector);
        self->Position = spot;
        self->LookAtVector = look;
        prepare!.Original(self);
        self->Position = ownSpot;
        self->LookAtVector = ownLook;
        moved = true;
        if (++frames != 30) return;
        Vector3 origin = self->RenderCamera->Origin;
        Works = Vector3.Distance(origin, spot) < 2f;
        // Only a view we can work out ourselves can be put back.
        Matrix4x4 taken = self->RenderCamera->ViewMatrix;
        sameSums = MathF.Abs(Off(Azimuth(taken), Azimuth(View(spot, look)))) < 0.01f;
        Plugin.Log.Info($"Cinematic camera: wanted {spot:F1}, the picture is taken from {origin:F1}, the game's own is at {ownSpot:F1}; view worked out {(sameSums ? "the same" : "differently")}");
    }

    private void Drawn(Manager* self)
    {
        render!.Original(self);
        if (!moved || !sameSums) return;
        moved = false;
        var active = Active();
        if (active == null || active->RenderCamera == null) return;
        var own = View(ownSpot, ownLook);
        own.M44 = active->RenderCamera->ViewMatrix.M44;
        active->RenderCamera->ViewMatrix = own;
        active->RenderCamera->Origin = ownSpot;
    }

    /// <summary>To be called where plugins draw, which is when VBM looks at the camera.</summary>
    public void CheckDirection()
    {
        if (frames < 40) return;
        var manager = CameraManager.Instance();
        var camera = manager == null ? null : manager->GetActiveCamera();
        if (camera == null || camera->SceneCamera.RenderCamera == null) return;
        var read = Azimuth(camera->SceneCamera.RenderCamera->ViewMatrix);
        var off = MathF.Abs(Off(read, camera->DirH));
        wrong = off > 0.15f ? wrong + 1 : 0;
        // The player turning the camera puts one a frame behind the other: only a lasting difference counts.
        bool? keeps = wrong >= 15 ? false : frames >= 100 && wrong == 0 ? true : KeepsDirection;
        if (keeps == KeepsDirection) return;
        KeepsDirection = keeps;
        Plugin.Log.Info($"Cinematic camera: others read {read * 180 / MathF.PI:F0}°, the controls say {camera->DirH * 180 / MathF.PI:F0}°: {(keeps == true ? "walking isn't touched" : "VBM would walk the wrong way in Legacy")}");
    }

    private static Matrix4x4 View(Vector3 at, Vector3 lookAt) => Matrix4x4.CreateLookAt(at, lookAt, Vector3.UnitY);

    private static float Azimuth(Matrix4x4 view) => MathF.Atan2(view.M13, view.M33);

    private static float Off(float a, float b) => MathF.IEEERemainder(a - b, MathF.Tau);
}
