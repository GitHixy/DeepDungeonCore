using System;
using System.Linq;
using System.Numerics;
using AutoPalace.Dungeons;
using AutoPalace.Game;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace AutoPalace.Cinema;

/// <summary>
/// A film of what the character does, on a key: the game's interface hidden, the camera cutting from shot to shot, and what
/// the bot is up to in a panel on the left. Only the picture changes: the bot plays on as it would.
/// </summary>
public sealed class Cinema(Plugin plugin) : IDisposable
{
    private readonly CinemaCamera camera = new();
    private readonly CinemaHud hud = new();
    private readonly CinemaBars bars = new();
    private readonly Random random = new();
    private Shot shot, shotBefore;
    private DateTime shotAt, lastFrame, uiHiddenAt;
    private float length, facing, heading, panning, reach, lost;
    private Vector3 stand, body, looked;
    private bool mirrored, wasFighting, waiting, keyWasDown;
    /// <summary>The monster in the picture, by its id: it stays the same for the whole shot, whatever we target meanwhile.</summary>
    private ulong filmed;
    private Foe? foe;
    private float foeGone, towards;
    /// <summary>Farther than this a monster isn't in the same picture as us.</summary>
    private const float FoeWithin = 25f;

    public bool On { get; private set; }

    public void Dispose()
    {
        if (On) Plugin.Framework.RunOnFrameworkThread(() => Stop("the plugin closes")).Wait(1000);
        camera.Dispose();
    }

    public void Update()
    {
        var key = plugin.Configuration.CinemaKey;
        var down = key != 0 && Plugin.KeyState.IsVirtualKeyValid(key) && Plugin.KeyState[key] && !Typing();
        if (down && !keyWasDown)
        {
            if (On) Stop("the key");
            // The four plugins may share the key: only the one playing answers.
            else if (plugin.Runner.Running) Start();
        }
        keyWasDown = down;
        if (!On) return;
        if (!plugin.Runner.Running)
        {
            Stop("the run is over");
            return;
        }
        if (Away())
        {
            // The game's own camera for loading screens and cutscenes; the film goes on after.
            if (!waiting)
            {
                camera.Stop();
                HideUi(false);
            }
            waiting = true;
            return;
        }
        if (GameActions.Player is not { } player)
        {
            Stop("nobody to film");
            return;
        }
        if (waiting && !Begin(player.Position, player.Rotation)) return;
        if (camera.Works == false)
        {
            Stop("the picture didn't follow");
            return;
        }
        // VBM would walk by the film's camera: the run comes first.
        if (camera.KeepsDirection == false && plugin.Runner.Running && Legacy)
        {
            Stop("VBM reads the film's direction");
            Plugin.ChatGui.PrintError("The cinematic camera would make the bot walk the wrong way here: switched off.", Dungeon.Current.PluginName);
            return;
        }
        if (uiHiddenAt != default && DateTime.UtcNow - uiHiddenAt > TimeSpan.FromSeconds(1))
        {
            uiHiddenAt = default;
            Plugin.Log.Debug($"Cinematic camera: windows left in the picture: {string.Join(", ", Addons.OpenWindows().Where(CinemaHud.Stays))}; all: {string.Join(", ", Addons.OpenWindows())}");
        }
        hud.Hide();
        Film(player, DateTime.UtcNow);
    }

    private static bool Legacy => !Plugin.GameConfig.UiControl.TryGetUInt("MoveMode", out var mode) || mode == 1;

    private static bool Away() => Plugin.Condition[ConditionFlag.BetweenAreas] || Plugin.Condition[ConditionFlag.BetweenAreas51]
        || Plugin.Condition[ConditionFlag.OccupiedInCutSceneEvent] || Plugin.Condition[ConditionFlag.WatchingCutscene];

    private static unsafe bool Typing()
    {
        var atk = RaptureAtkModule.Instance();
        return ImGui.GetIO().WantTextInput || (atk != null && atk->IsTextInputActive());
    }

    private void Start()
    {
        if (GameActions.Player is not { } player || Away() || !Begin(player.Position, player.Rotation)) return;
        On = true;
        Plugin.Log.Info($"Cinematic camera on ({(Legacy ? "Legacy" : "Standard")} movement)");
    }

    private bool Begin(Vector3 feet, float rotation)
    {
        lastFrame = DateTime.UtcNow;
        heading = rotation;
        wasFighting = GameActions.InCombat;
        filmed = 0;
        foe = null;
        FindFoe(feet, wasFighting, 0f);
        Cut(feet, wasFighting, lastFrame, true);
        if (!camera.Start(stand, looked))
        {
            if (On) Stop("the camera can't be moved");
            Plugin.ChatGui.PrintError("The cinematic camera doesn't work here.", Dungeon.Current.PluginName);
            return false;
        }
        waiting = false;
        HideUi(true);
        return true;
    }

    private void Stop(string why)
    {
        On = waiting = false;
        camera.Stop();
        HideUi(false);
        Plugin.Log.Info($"Cinematic camera off: {why}");
    }

    private void Film(IPlayerCharacter player, DateTime now)
    {
        var passed = Math.Clamp((float)(now - lastFrame).TotalSeconds, 0f, 0.1f);
        lastFrame = now;
        var feet = player.Position;
        var fighting = GameActions.InCombat;
        var age = (float)(now - shotAt).TotalSeconds;
        body = ShotRule.Trail(body, ShotRule.Look(feet), passed);
        var distance = Vector3.Distance(stand, body);
        FindFoe(feet, fighting, passed);
        var boss = plugin.Runner.Snap.IsBossFloor;
        // A boss fight has its own beginning and its own end.
        Shot? asked = !boss || fighting == wasFighting || GameActions.IsDead ? null : fighting ? Shot.Reveal : Shot.Victory;
        lost = Hidden(stand, body) || distance < ShotRule.Squeezed ? lost + passed : 0f;
        if (asked != null || ShotRule.Over(shot, age, length, distance) || (ShotRule.NeedsFoe(shot) && foeGone > 1.2f) || (fighting && !wasFighting && age > ShotRule.Shortest)
            || (lost > ShotRule.LostFor && age > ShotRule.Shortest))
        {
            var was = shot;
            var why = lost > ShotRule.LostFor ? $"lost from view ({(distance < ShotRule.Squeezed ? "no room" : hiddenBy)})" : "over";
            // With no better one to go to, one that moves with us goes on.
            if (Cut(feet, fighting, now, ShotRule.Stands(shot) || age >= length || foeGone > 1.2f, asked))
            {
                Plugin.Log.Debug($"Cinematic camera: {was} {why} after {age:F1}s, now {shot}");
                age = 0f;
            }
        }
        wasFighting = fighting;
        heading = ShotRule.Heading(heading, player.Rotation);
        // The circle has its own turn: following ours on top would make it lurch.
        if (shot is not (Shot.Orbit or Shot.Victory)) facing = ShotRule.Pan(facing, Heading(shot), ref panning, passed);
        var done = ShotRule.Progress(age, length);
        looked = ShotRule.Trail(looked, ShotRule.Aim(shot, body, foe, done), passed * 0.3f);
        if (!ShotRule.Stands(shot))
        {
            var spot = Spot(shot, age);
            reach = ShotRule.Reach(reach, Vector3.Distance(body, InSight(body, spot)), passed);
            stand = body + Vector3.Normalize(spot - body) * reach;
        }
        looked = ShotRule.Centred(stand, ShotRule.Look(feet), looked, ShotRule.Off(shot, foe != null, done));
        camera.Place(stand, looked);
    }

    private Vector3 Spot(Shot s, float seconds) => ShotRule.Spot(s, body - ShotRule.Look(Vector3.Zero), facing, mirrored, seconds, length, foe ?? default);

    /// <summary>Where a shot is built from: the way to the monster, or the way we face.</summary>
    private float Heading(Shot s) => ShotRule.NeedsFoe(s) ? towards : heading;

    /// <summary>
    /// The monster to film: the one in the picture while it's there, then the one we target. Dead or gone, the shot keeps
    /// the place where it was for a moment.
    /// </summary>
    private void FindFoe(Vector3 feet, bool fighting, float passed)
    {
        IBattleNpc? Near(IGameObject? o)
            => o is IBattleNpc { IsDead: false } n && GameActions.IsEnemy(n) && Vector3.Distance(n.Position, feet) < FoeWithin ? n : null;
        var now = filmed == 0 ? null : Near(Plugin.ObjectTable.SearchById(filmed));
        if (now == null || !ShotRule.NeedsFoe(shot)) now = (fighting ? Near(Plugin.TargetManager.Target) : null) ?? now;
        if (now == null)
        {
            foeGone += passed;
            if (foeGone > 1.2f || !ShotRule.NeedsFoe(shot)) (foe, filmed) = (null, 0);
            return;
        }
        foeGone = 0f;
        var same = filmed == now.GameObjectId && foe != null;
        filmed = now.GameObjectId;
        foe = new Foe(same ? ShotRule.Trail(foe!.Value.Feet, now.Position, passed * 0.5f) : now.Position, now.HitboxRadius);
        var way = ShotRule.Towards(feet, now.Position);
        towards = same ? ShotRule.Heading(towards, way) : way;
    }

    /// <summary>Another shot; false when none has a clear view and the one going on may stay.</summary>
    /// <param name="asked">The one this moment calls for, when there's room for it.</param>
    private bool Cut(Vector3 feet, bool fighting, DateTime now, bool must, Shot? asked = null)
    {
        lost = 0f;
        var lengthBefore = length;
        length = 6f + 4f * random.NextSingle();
        var (oldBody, oldFacing, oldSide) = (body, facing, mirrored);
        body = ShotRule.Look(feet);
        // Behind a cut nobody sees the camera turn.
        mirrored = random.Next(2) == 0;
        var next = asked is { } special && (foe != null || !ShotRule.NeedsFoe(special)) && Fits(special) ? special
            : ShotRule.Next(fighting, shot, shotBefore, random.NextDouble, Fits, foe, plugin.Runner.Snap.IsBossFloor);
        if (next == null && !must)
        {
            (body, facing, mirrored, length) = (oldBody, oldFacing, oldSide, lengthBefore);
            return false;
        }
        panning = 0f;
        (shotBefore, shot) = (shot, next ?? Shot.Follow);
        facing = Heading(shot);
        looked = ShotRule.Aim(shot, body, foe, 0f);
        stand = InSight(body, Spot(shot, 0f));
        reach = Vector3.Distance(body, stand);
        shotAt = now;
        return true;
    }

    /// <summary>There's room for it and nothing hides us, on one side of us or the other.</summary>
    private bool Fits(Shot s)
    {
        facing = Heading(s);
        for (var side = 0; side < 2; side++)
        {
            if (Room(Spot(s, 0f)) && (!ShotRule.Travels(s) || Room(Spot(s, length)))) return true;
            mirrored = !mirrored;
        }
        return false;

        bool Room(Vector3 spot) => Walls.Free(body, spot) >= Vector3.Distance(body, spot) * ShotRule.Room && !Hidden(InSight(body, spot), body, s);
    }

    private string hiddenBy = "";

    /// <summary>
    /// Most of the character can't be seen from there: rays to the head, the knees and both shoulders, from the camera and
    /// back, since some walls stop a ray from one side only. Then the bodies in between.
    /// </summary>
    private bool Hidden(Vector3 from, Vector3 look, Shot? of = null)
    {
        var way = look - from;
        var side = Vector3.Normalize(new Vector3(way.Z, 0f, -way.X) + new Vector3(1e-4f, 0f, 0f)) * 0.35f;
        var covered = 0;
        foreach (var part in new[] { look, look + new Vector3(0f, 0.5f, 0f), look - new Vector3(0f, 0.7f, 0f), look + side, look - side })
        {
            var length = Vector3.Distance(from, part);
            if (Walls.Free(from, part) < length - 0.3f || Walls.Free(part, from) < length - 0.3f) covered++;
        }
        if (covered >= 3)
        {
            hiddenBy = $"{covered} rays of 5 stopped";
            return true;
        }
        var other = Plugin.ObjectTable.OfType<IBattleNpc>()
            .FirstOrDefault(n => !n.IsDead && !(n.GameObjectId == filmed && (of ?? shot) == Shot.Eyes) && n.HitboxRadius > 0.5f && ShotRule.Covers(n.Position, n.HitboxRadius, from, look));
        if (other != null) hiddenBy = $"{other.Name} in between";
        return other != null;
    }

    private static Vector3 InSight(Vector3 look, Vector3 spot) => ShotRule.BeforeTheWall(look, spot, Walls.Free(look, spot));

    private void HideUi(bool hide)
    {
        if (hide)
        {
            hud.Hide();
            uiHiddenAt = DateTime.UtcNow;
        }
        else hud.Show();
        Plugin.PluginInterface.UiBuilder.DisableUserUiHide = hide;
    }

    /// <summary>The panel, and a look at what VBM reads in this same moment.</summary>
    public void Draw()
    {
        if (waiting) return;
        camera.CheckDirection();
        bars.Draw();
        plugin.Overlay.DrawBeside();
    }

    /// <summary>The key being held, for the settings page to pick; none when it isn't a single one.</summary>
    public static int Held()
    {
        var found = 0;
        foreach (var key in Plugin.KeyState.GetValidVirtualKeys())
        {
            if (key is VirtualKey.LBUTTON or VirtualKey.RBUTTON or VirtualKey.ESCAPE || !Plugin.KeyState[key]) continue;
            if (found != 0) return 0;
            found = (int)key;
        }
        return found;
    }
}
