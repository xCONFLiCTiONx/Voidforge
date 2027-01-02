using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using ImGuiNET;
using Voidforge.Engine;
using Voidforge.Model;
using Voidforge.Render;

namespace Voidforge.UI;

public sealed class GameHud
{
    private readonly GameEngine _engine;
    private int _overviewTab; // 0 = Space, 1 = Warp Sites
    private int _overviewFilter; // 0 = All, 1 = Ore, 2 = Hostiles, 3 = Nav
    private float _lastModuleRackH;
    private int _stationTab;  // 0 = Ship Layout, 1 = Hangar/Market, 2 = Shipyard, 3 = Industry, 4 = Agent Contracts
    private int _fittingRightTab; // 0 = Module Store, 1 = Module Vault
    private int _fittingSlotFilter; // 0 = All, 1 = High, 2 = Mid, 3 = Low
    private int _hangarSubTab; // 0 = Local Hangar, 1 = Places (All Station Assets)
    private string? _placesTransferDestSystemId;
    private string? _placesFilterSystemId; // null = ALL STATIONS
    private readonly HashSet<StationItemKey> _placesSelectedItems = new();

    private enum LayoutDragSource { None, FittedSlot, Vault, Store }
    private LayoutDragSource _layoutDragSource = LayoutDragSource.None;
    private string? _layoutDragModuleId;
    private int _layoutDragFromSlotIndex = -1;
    private ModuleSlotType _layoutDragSlotType;
    private bool _layoutDragDropHandled;
    private float _warpDistanceKm; // 0, 10, 30, 50 km
    private bool _syncBuffersInit;
    private string _syncUrlInput = "";
    private string _gjUserInput = "";
    private string _gjTokenInput = "";
    private string _gjKeyInput = "";
    private bool _gjInputsLoaded;
    private string _syncProfileInput = "default";
    private string _syncKeyInput = "";
    private string? _selectedMapSystemId;
    private Vector2 _mapPan = Vector2.Zero;
    private float _mapZoom = 1.75f;
    private bool _mapNeedsRegionAutoFocus = true;
    private string? _lastMapRegion;
    private string? _contextEntityId;
    private bool _openContextPopup;
    private bool _openSpaceContextPopup;
    private float _hudTime;
    private string _newProfileName = "";
    private bool _loginSyncBuffersInit;
    private bool _loginShowCloudSync;
    private string? _inspectedModuleId;
    private int _inspectedModuleSlotIndex = -1;
    private string _chatInput = "";
    private int _tradeSubTab;
    private string? _tradeFilterShipId; // null = current active ship
    private int _frostbiteTexId;
    private int _frostbiteTexW;
    private int _frostbiteTexH;
    private bool _frostbiteTexTried;
    private Vector2 _inspectedModulePos;
    private bool _showAllModulesFilter;

    // Long-press drag-to-reorder state for module rack
    private int _modPressSlotIndex = -1;
    private ModuleSlotType _modPressSlotType;
    private float _modPressStartTime;
    private bool _modDragging;
    private const float ModLongPressSec = 0.38f;

    private enum HangarSellCategory { Ore, MoonOre, Loot, Mineral }
    private HangarSellCategory _customSellCategory;
    private int _customSellEnumId;
    private string _customSellName = "";
    private long _customSellBasePrice;
    private int _customSellQty = 1;
    private bool _openCustomSellPopup;

    private readonly UpdateChecker _updater = new();

    public event Action? ToggleFullscreenRequested;
    public event Action? ExitRequested;
    public event Action? ResetCameraRequested;

    public void OpenEntityContextMenu(string entityId)
    {
        _contextEntityId = entityId;
        _openContextPopup = true;
    }

    private (float X, float Z)? _spaceContextWorldPos;

    public void OpenSpaceContextMenu((float X, float Z)? worldPos = null)
    {
        _spaceContextWorldPos = worldPos;
        _openSpaceContextPopup = true;
    }

    public GameHud(GameEngine engine)
    {
        _engine = engine;
    }

    public void Draw(int width, int height, float scale, IReadOnlyList<ProjectedEntity> projected, float fps, string gpuName, IReadOnlyList<ProjectedFloatingText>? floatingTexts = null)
    {
        if (width <= 0 || height <= 0) return;
        _hudTime += ImGui.GetIO().DeltaTime;
        var s = _engine.State;

        if (s.ShowLoginScreen)
        {
            DrawLoginScreen(s, width, height, scale);
            if (!string.IsNullOrEmpty(s.StatusToast))
                DrawToast(s.StatusToast, width, height, scale);
            return;
        }

        // 1. 3D-Projected Tactical Target Brackets & Subtle Floating Combat/Mining Numbers
        if (s.FlightMode != FlightMode.Docked && s.ActiveOverlay == ActiveOverlay.None)
        {
            DrawTacticalBrackets(s, projected, scale, _hudTime);
            if (floatingTexts is { Count: > 0 })
                DrawFloatingTexts(floatingTexts, scale);
        }

        bool warpLocked = s.FlightMode is FlightMode.Aligning or FlightMode.Warping or FlightMode.Jumping;

        // 2. Top-Left System, Credits & NeoCom Bar
        DrawTopLeftBar(s, scale, width, height, fps, gpuName);

        // 3. Top-Center Status / Warp / Danger Banner
        DrawTopCenterBanners(s, width, scale);

        // One-time AEGIS Police Standing Jump Warning Modal
        if (!string.IsNullOrEmpty(s.PendingPoliceWarningSystemId))
        {
            string targetName = GalaxyMap.SystemById.TryGetValue(s.PendingPoliceWarningSystemId, out var ts) ? ts.Name : s.PendingPoliceWarningSystemId;
            string regionName = s.PendingPoliceWarningRegion ?? "this region";
            int polScore = s.PendingPoliceWarningStanding;
            ImGui.SetNextWindowPos(new Vector2(width * 0.5f, height * 0.5f), ImGuiCond.Always, new Vector2(0.5f, 0.5f));
            ImGui.SetNextWindowSize(new Vector2(460f * scale, 0f), ImGuiCond.Always);
            ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0.08f, 0.08f, 0.10f, 0.96f));
            ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(0.937f, 0.267f, 0.267f, 0.90f));
            if (ImGui.Begin("AEGIS POLICE WARNING##PoliceJumpWarn", ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoMove))
            {
                UiTextColored(new Vector4(0.937f, 0.267f, 0.267f, 1f), $"HOSTILE POLICE STANDING IN {regionName.ToUpperInvariant()} ({polScore:+0;-0;0})");
                ImGui.Spacing();
                ImGui.TextWrapped($"You are about to jump into {targetName}, where your police security score is {polScore} (below 0). AEGIS Police will immediately attack you on arrival!");
                ImGui.Spacing();
                ImGui.TextWrapped("Are you sure you want to proceed?");
                ImGui.Spacing();
                UiTextColored(new Vector4(0.980f, 0.678f, 0.247f, 1f), "Note: This is a one-time warning. Always check your police security score before entering a system with valuables.");
                ImGui.Spacing();
                ImGui.Separator();
                ImGui.Spacing();
                if (ImGui.Button("Cancel##PolWarnCancel", new Vector2(120f * scale, 30f * scale)))
                {
                    _engine.CancelPoliceWarningJump();
                }
                ImGui.SameLine(0f, 12f * scale);
                ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.75f, 0.16f, 0.16f, 1f));
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.90f, 0.22f, 0.22f, 1f));
                if (ImGui.Button("Jump Anyway##PolWarnConfirm", new Vector2(150f * scale, 30f * scale)))
                {
                    _engine.ConfirmPoliceWarningJump();
                }
                ImGui.PopStyleColor(2);
                ImGui.End();
            }
            ImGui.PopStyleColor(2);
        }

        // 4. Locked Target Cards (EVE-style horizontal target strip)
        if (s.FlightMode != FlightMode.Docked && s.ActiveOverlay == ActiveOverlay.None && s.LockedEntityIds.Count > 0)
        {
            if (warpLocked) ImGui.BeginDisabled();
            DrawLockedTargetsBar(s, width, scale);
            if (warpLocked) ImGui.EndDisabled();
        }

        // 5. Right-Side Tactical Overview (Space Entities & Warp Sites)
        if (s.ActiveOverlay == ActiveOverlay.None)
        {
            DrawOverviewPanel(s, width, height, scale);
        }

        // 6. Bottom-Center Ship Wheel + Bottom-Right Module Rack
        if (s.FlightMode != FlightMode.Docked && s.ActiveOverlay == ActiveOverlay.None)
        {
            if (warpLocked) ImGui.BeginDisabled();
            DrawShipWheel(s, width, height, scale);
            DrawModuleRack(s, width, height, scale);
            if (warpLocked) ImGui.EndDisabled();
        }

        // 7. Bottom-Left Combat & Activity Log
        if (s.ActiveOverlay == ActiveOverlay.None)
            DrawCombatLog(s, height, scale);

        // 9. Full-Screen Modals / Overlays
        switch (s.ActiveOverlay)
        {
            case ActiveOverlay.Station:
                if (s.FlightMode == FlightMode.Docked)
                    DrawStationOverlay(s, width, height, scale);
                break;
            case ActiveOverlay.StarMap:  DrawStarMapOverlay(s, width, height, scale); break;
            case ActiveOverlay.Skills:   DrawSkillsOverlay(s, width, height, scale); break;
            case ActiveOverlay.Moons:    DrawMoonsOverlay(s, width, height, scale); break;
            case ActiveOverlay.Conquest: DrawConquestOverlay(s, width, height, scale); break;
            case ActiveOverlay.Cargo:       DrawCargoOverlay(s, width, height, scale); break;
            case ActiveOverlay.Wealth:      DrawWealthOverlay(s, width, height, scale); break;
            case ActiveOverlay.MiningGuide: DrawMiningGuideOverlay(s, width, height, scale); break;
            case ActiveOverlay.Contracts:   DrawContractsOverlay(s, width, height, scale); break;
            case ActiveOverlay.Trophies:    DrawTrophiesOverlay(s, width, height, scale); break;
            case ActiveOverlay.Settings:    DrawSettingsOverlay(s, width, height, scale); break;
            case ActiveOverlay.Victory:  DrawVictoryOverlay(s, width, height, scale); break;
        }

        // 10. Offline Progress Summary, Daily Login Bonus & Alien Space Warning Modals
        if (s.OfflineSummary != null)
            DrawOfflineSummaryModal(s.OfflineSummary, width, height, scale);
        if (s.PendingLoginBonus != null)
            DrawLoginBonusModal(s.PendingLoginBonus, width, height, scale);
        else if (s.PendingVeteranReward != null)
            DrawVeteranRewardModal(s.PendingVeteranReward, width, height, scale);
        if (s.ShowAlienWarningModal)
            DrawAlienWarningModal(width, height, scale);
        if (s.ShowFriendlyFireWarningModal)
            DrawFriendlyFireWarningModal(s, width, height, scale);

        // 11. Right-Click 3D Entity & Space Context Menus (100% Mouse EVE Tactical Control)
        DrawEntityContextPopup(s);
        DrawSpaceContextPopup(s);
        DrawModuleInfoWindow(s, width, height, scale);

        // 12. Always-Topmost Toast Notification (renders over all overlays, menus & modals)
        if (!string.IsNullOrEmpty(s.StatusToast))
            DrawToast(s.StatusToast, width, height, scale);
        if (!string.IsNullOrEmpty(s.TrophyToastTitle))
            DrawTrophyToast(s.TrophyToastTitle, s.TrophyToastDifficulty, width, height, scale);
    }

    private void DrawEntityContextPopup(GameState s)
    {
        if (_openContextPopup)
        {
            ImGui.OpenPopup("##EntityCtxMenu");
            _openContextPopup = false;
        }
        if (ImGui.BeginPopup("##EntityCtxMenu"))
        {
            var e = s.Entities.FirstOrDefault(x => x.Id == _contextEntityId);
            if (e != null)
            {
                bool locked = s.LockedEntityIds.Contains(e.Id);
                UiTextColored(new Vector4(0.169f, 0.584f, 0.910f, 1f), e.Name);
                ImGui.Separator();
                if (ImGui.MenuItem(locked ? "Unlock Target" : "Lock Target")) _engine.ToggleLockEntity(e.Id);
                if (ImGui.MenuItem($"Orbit ({s.Settings.OrbitRangeKm:0} km)")) { _engine.SelectEntity(e.Id); _engine.SetFlightMode(FlightMode.Orbit); }
                if (ImGui.BeginMenu("Orbit At..."))
                {
                    foreach (float km in GameEngine.OrbitRangePresetsKm)
                    {
                        if (ImGui.MenuItem($"{km:0} km"))
                            _engine.OrbitEntityAtRange(e.Id, km);
                    }
                    ImGui.EndMenu();
                }
                if (ImGui.MenuItem("Approach")) { _engine.SelectEntity(e.Id); _engine.SetFlightMode(FlightMode.Approach); }
                if (ImGui.MenuItem("Keep at Range")) { _engine.SelectEntity(e.Id); _engine.SetFlightMode(FlightMode.KeepAtRange); }
                if (e.Type is EntityType.Station or EntityType.Stargate or EntityType.Wreck or EntityType.Stash or EntityType.SovBeacon or EntityType.MoonNode or EntityType.RiftExit)
                {
                    string act = e.Type switch
                    {
                        EntityType.Station   => "Dock at Starport",
                        EntityType.Stargate  => "Jump Gate",
                        EntityType.Wreck     => "Loot Wreck",
                        EntityType.Stash     => "Crack Relic Vault",
                        EntityType.SovBeacon => "Claim Sovereignty",
                        EntityType.RiftExit  => "Extract from Xenorift",
                        _                    => "Open Moon Menu"
                    };
                    if (ImGui.MenuItem(act)) _engine.InteractWithEntity(e.Id);
                }
            }
            ImGui.EndPopup();
        }
    }

    private void DrawSpaceContextPopup(GameState s)
    {
        if (_openSpaceContextPopup)
        {
            ImGui.OpenPopup("##SpaceCtxMenu");
            _openSpaceContextPopup = false;
        }
        if (ImGui.BeginPopup("##SpaceCtxMenu"))
        {
            UiTextColored(new Vector4(0.000f, 0.471f, 0.831f, 1f), $"{s.CurrentSystem.Name} — SPACE MENU");
            ImGui.Separator();

            bool warpLocked = s.FlightMode is FlightMode.Aligning or FlightMode.Warping or FlightMode.Jumping;
            if (_spaceContextWorldPos.HasValue)
            {
                if (warpLocked) ImGui.BeginDisabled();
                if (ImGui.MenuItem("Move Here"))
                {
                    var pt = _spaceContextWorldPos.Value;
                    _engine.FlyToPoint(pt.X, pt.Z);
                }
                if (warpLocked) ImGui.EndDisabled();
                ImGui.Separator();
            }

            if (ImGui.BeginMenu("Warp To (0 km)"))
            {
                foreach (var site in s.WarpSites.Where(w => w.Discovered && w.Id != s.CurrentSiteId).ToList())
                {
                    float au = _engine.GetSiteDistanceAu(s, site);
                    if (ImGui.MenuItem($"{site.Name} ({au:0.1} AU)##w0_{site.Id}"))
                        _engine.WarpToSite(site.Id, 0f);
                }
                ImGui.EndMenu();
            }
            if (ImGui.BeginMenu("Warp To (30 km)"))
            {
                foreach (var site in s.WarpSites.Where(w => w.Discovered && w.Id != s.CurrentSiteId).ToList())
                {
                    float au = _engine.GetSiteDistanceAu(s, site);
                    if (ImGui.MenuItem($"{site.Name} ({au:0.1} AU)##w30_{site.Id}"))
                        _engine.WarpToSite(site.Id, 30f);
                }
                ImGui.EndMenu();
            }
            ImGui.Separator();
            if (ImGui.MenuItem("System Scan [S]")) _engine.TriggerSystemScan();
            if (ImGui.MenuItem("Dock at Starport")) _engine.DockAtCurrentStation();
            if (ImGui.MenuItem("Stop Ship [Space]")) _engine.SetFlightMode(FlightMode.Idle);
            if (ImGui.MenuItem("Reset Camera [R]")) ResetCameraRequested?.Invoke();
            ImGui.EndPopup();
        }
    }

    private static void DrawFloatingTexts(IReadOnlyList<ProjectedFloatingText> texts, float scale)
    {
        var dl = ImGui.GetBackgroundDrawList();
        var font = ImGui.GetFont();
        float baseFontSize = ImGui.GetFontSize();

        foreach (var ft in texts)
        {
            float p = ft.Progress;
            float easeOut = 1f - (1f - p) * (1f - p);
            float alpha = p < 0.15f ? (p / 0.15f) : (1f - Math.Clamp((p - 0.35f) / 0.65f, 0f, 1f));
            alpha *= 0.88f;
            if (alpha <= 0.02f) continue;

            float fontSize = baseFontSize * (ft.IsCrit ? 1.12f : 0.94f);
            float rise = easeOut * (ft.IsCrit ? 34f : 26f) * scale;
            var sz = font.CalcTextSizeA(fontSize, float.MaxValue, 0f, ft.Text);
            var pos = new Vector2(ft.ScreenX - sz.X * 0.5f, ft.ScreenY - rise - sz.Y * 0.5f);

            uint shadowCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0.04f, 0.04f, 0.06f, alpha * 0.82f));
            uint textCol = ImGui.ColorConvertFloat4ToU32(new Vector4(ft.R, ft.G, ft.B, alpha));
            dl.AddText(font, fontSize, pos + new Vector2(1f, 1f), shadowCol, ft.Text);
            dl.AddText(font, fontSize, pos, textCol, ft.Text);
        }
    }

    private static void DrawTacticalBrackets(GameState s, IReadOnlyList<ProjectedEntity> projected, float scale, float hudTime)
    {
        var dl = ImGui.GetBackgroundDrawList();
        var entityMap = new Dictionary<string, SpaceEntity>(s.Entities.Count);
        foreach (var ent in s.Entities)
            entityMap[ent.Id] = ent;

        foreach (var p in projected)
        {
            if (!p.Visible || !entityMap.TryGetValue(p.EntityId, out var e)) continue;

            bool isSelected = s.SelectedEntityId == e.Id;
            bool isLocked = s.LockedEntityIds.Contains(e.Id);
            uint col = e.Type switch
            {
                EntityType.PirateRat    => e.IsDreadnought ? 0xFF2080FA : e.IsAlien ? 0xFF5EC522 : 0xFF4444EF, // Dread gold, Alien emerald, Pirate red
                EntityType.WarpBubble   => 0xFF9E3DF5, // ABGR vibrant magenta
                EntityType.Station      => 0xFF5EC522, // green
                EntityType.Stargate     => 0xFFF8BD38, // cyan
                EntityType.RiftExit     => 0xFF5EC522, // emerald rift conduit
                EntityType.Stash        => 0xFFFC84C0, // purple
                EntityType.SovBeacon    => 0xFF3FADFA, // gold
                EntityType.Asteroid     => isLocked ? 0xFFD47800 : 0xFFAABBCC,
                _                       => 0xFFAAAAAA
            };

            float r = (isSelected || isLocked ? 18f : 11f) * scale;
            var c = new Vector2(p.ScreenX, p.ScreenY);

            // Corner tactical brackets
            float t = r * 0.45f;
            float thick = (isSelected || isLocked ? 2.2f : 1.3f) * scale;
            dl.AddLine(new Vector2(c.X - r, c.Y - r), new Vector2(c.X - r + t, c.Y - r), col, thick);
            dl.AddLine(new Vector2(c.X - r, c.Y - r), new Vector2(c.X - r, c.Y - r + t), col, thick);
            dl.AddLine(new Vector2(c.X + r, c.Y - r), new Vector2(c.X + r - t, c.Y - r), col, thick);
            dl.AddLine(new Vector2(c.X + r, c.Y - r), new Vector2(c.X + r, c.Y - r + t), col, thick);
            dl.AddLine(new Vector2(c.X - r, c.Y + r), new Vector2(c.X - r + t, c.Y + r), col, thick);
            dl.AddLine(new Vector2(c.X - r, c.Y + r), new Vector2(c.X - r, c.Y + r - t), col, thick);
            dl.AddLine(new Vector2(c.X + r, c.Y + r), new Vector2(c.X + r - t, c.Y + r), col, thick);
            dl.AddLine(new Vector2(c.X + r, c.Y + r), new Vector2(c.X + r, c.Y + r - t), col, thick);

            if (isLocked)
            {
                float rot = hudTime * 1.6f;
                for (int k = 0; k < 4; k++)
                {
                    float a0 = rot + k * MathF.PI * 0.5f;
                    dl.PathArcTo(c, r + 6f * scale, a0, a0 + 0.65f, 10);
                    dl.PathStroke(0xEE2080F3, ImDrawFlags.None, 2.0f * scale);
                }
            }

            if (isSelected || isLocked || e.Type is EntityType.PirateRat or EntityType.WarpBubble or EntityType.Station or EntityType.Stargate or EntityType.SovBeacon or EntityType.RiftExit)
            {
                string label = $"{e.Name} [{p.DistanceKm:0.0} km]";
                dl.AddText(new Vector2(c.X + r + 5f * scale, c.Y - 8f * scale), col, label);
            }

            if (e.Type is EntityType.PirateRat or EntityType.WarpBubble && e.MaxShield + e.MaxArmor + e.MaxHull > 0f)
            {
                float hpPct = (e.Shield + e.Armor + e.Hull) / (e.MaxShield + e.MaxArmor + e.MaxHull);
                float bw = 42f * scale;
                float bh = 4f * scale;
                var b0 = new Vector2(c.X - bw * 0.5f, c.Y + r + 4f * scale);
                dl.AddRectFilled(b0, new Vector2(b0.X + bw, b0.Y + bh), 0xCC121214);
                dl.AddRectFilled(b0, new Vector2(b0.X + bw * Math.Clamp(hpPct, 0f, 1f), b0.Y + bh),
                    e.Type == EntityType.WarpBubble ? 0xFF9E3DF5u : 0xFF4444EFu);
            }
        }
    }

    private void DrawLockedTargetsBar(GameState s, int width, float scale)
    {
        float panelW = 340f * scale;
        float rightEdge = width - panelW - 26f * scale;
        ImGui.SetNextWindowPos(new Vector2(rightEdge, 14f * scale), ImGuiCond.Always, new Vector2(1f, 0f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(6f * scale, 4f * scale));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8f * scale, 2f * scale));
        ImGui.Begin("##LockedTargets",
            ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.AlwaysAutoResize |
            ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoScrollbar);

        var dl = ImGui.GetWindowDrawList();
        var ids = s.LockedEntityIds.ToList();
        float cellW = 76f * scale;
        float circleR = 26f * scale;
        float ringR = 28.5f * scale;
        float ringThick = 4.0f * scale;
        float xBtnR = 8.5f * scale;

        for (int idx = 0; idx < ids.Count; idx++)
        {
            var id = ids[idx];
            var e = s.Entities.FirstOrDefault(x => x.Id == id);
            if (e == null) continue;
            if (idx > 0) ImGui.SameLine(0f, 8f * scale);

            float d = GameEngine.Dist(s.ShipX, s.ShipY, s.ShipZ, e.X, e.Y, e.Z);
            bool isSel = s.SelectedEntityId == e.Id;

            ImGui.BeginGroup();
            var cellOrigin = ImGui.GetCursorScreenPos();
            var center = new Vector2(cellOrigin.X + cellW * 0.5f, cellOrigin.Y + ringR + 5f * scale);
            var xCenter = new Vector2(center.X + circleR * 0.74f, center.Y - circleR * 0.74f);

            // 1. Hit-test top-right X untarget button first
            ImGui.SetCursorScreenPos(new Vector2(xCenter.X - xBtnR - 2f * scale, xCenter.Y - xBtnR - 2f * scale));
            bool xClicked = ImGui.InvisibleButton($"##ulk_{e.Id}", new Vector2((xBtnR + 2f * scale) * 2f, (xBtnR + 2f * scale) * 2f));
            bool xHovered = ImGui.IsItemHovered();
            if (xHovered) ImGui.SetTooltip("Untarget");
            if (xClicked) _engine.ToggleLockEntity(e.Id);

            // 2. Hit-test main round target medallion
            ImGui.SetCursorScreenPos(new Vector2(center.X - ringR - 2f * scale, center.Y - ringR - 2f * scale));
            bool circleClicked = ImGui.InvisibleButton($"##lk_{e.Id}", new Vector2((ringR + 2f * scale) * 2f, (ringR + 2f * scale) * 2f));
            bool circleHovered = ImGui.IsItemHovered() && !xHovered;
            if (circleClicked && !xClicked) _engine.SelectEntity(e.Id);

            // Compute outer-edge life/ore ring fraction & color
            float ringFrac = 1f;
            uint ringCol = 0xFF22D3EE; // cyan default
            string subStat = $"{d:0.0} km";
            uint subStatCol = 0xFFA1A1AA;

            float maxTotalHp = e.MaxShield + e.MaxArmor + e.MaxHull;
            if (maxTotalHp > 0f && e.Type != EntityType.Asteroid)
            {
                float curHp = e.Shield + e.Armor + e.Hull;
                ringFrac = Math.Clamp(curHp / maxTotalHp, 0f, 1f);
                ringCol = e.Shield > 0.5f ? 0xFFEEB822u // ABGR cyan-blue
                        : e.Armor > 0.5f  ? 0xFF0B9EF5u // ABGR amber
                                          : 0xFF4444EFu; // ABGR red
                int pct = (int)MathF.Round(ringFrac * 100f);
                subStat = e.ScramStrength > 0 ? $"{pct}% SCRAM" : $"{pct}%";
                subStatCol = e.Type == EntityType.PirateRat ? 0xFF5555F5u : 0xFFEED322u;
            }
            else if (e.Type == EntityType.Asteroid && e.MaxUnits > 0)
            {
                ringFrac = Math.Clamp(e.RemainingUnits / (float)e.MaxUnits, 0f, 1f);
                var oreVec = e.OreType.HasValue ? HexToVec4(ResourceCatalog.Ore(e.OreType.Value).ColorHex) : new Vector4(0.98f, 0.68f, 0.25f, 1f);
                ringCol = ImGui.ColorConvertFloat4ToU32(oreVec);
                subStat = $"{e.RemainingUnits:N0} u";
                subStatCol = ringCol;
            }
            else if (e.CrackProgress > 0f)
            {
                ringFrac = Math.Clamp(e.CrackProgress, 0f, 1f);
                ringCol = 0xFFEED322u;
                subStat = $"{(int)(ringFrac * 100f)}%";
                subStatCol = ringCol;
            }

            // Draw selected halo
            if (isSel)
            {
                dl.AddCircle(center, ringR + 3.5f * scale, 0xCCD47800u, 40, 2.0f * scale);
                dl.AddCircleFilled(center, ringR + 2.5f * scale, 0x22D47800u, 40);
            }
            else if (circleHovered)
            {
                dl.AddCircle(center, ringR + 2.5f * scale, 0x88FFFFFFu, 40, 1.5f * scale);
            }

            // Draw dark round medallion interior
            uint bgFill = isSel ? 0xEB1E242Cu : 0xE6141418u;
            dl.AddCircleFilled(center, circleR, bgFill, 36);
            dl.AddCircle(center, circleR - 1f * scale, 0x44FFFFFFu, 36, 1.0f * scale);

            // Draw outer-edge life / ore ring track
            dl.AddCircle(center, ringR, 0xAA1F1F26u, 40, ringThick);

            // Draw outer-edge life / ore progress arc (12 o'clock clockwise)
            if (ringFrac > 0.005f)
            {
                float startA = -MathF.PI * 0.5f;
                float endA = startA + MathF.PI * 2f * ringFrac;
                dl.PathClear();
                dl.PathArcTo(center, ringR, startA, endA, 36);
                dl.PathStroke(ringCol, ImDrawFlags.None, ringThick);
            }

            // Draw ship / ore / entity icon inside the circle
            DrawLockedTargetEntityIcon(dl, center, circleR * 0.64f, e);

            // Draw top-right small X untarget badge
            uint xBg = xHovered ? 0xFF3333D8u : 0xF018181Eu;
            uint xBorder = xHovered ? 0xFF6666FFu : 0xBB555566u;
            uint xFg = xHovered ? 0xFFFFFFFFu : 0xFFD4D4DCu;
            dl.AddCircleFilled(xCenter, xBtnR, xBg, 18);
            dl.AddCircle(xCenter, xBtnR, xBorder, 18, 1.2f * scale);
            float xr = xBtnR * 0.44f;
            dl.AddLine(new Vector2(xCenter.X - xr, xCenter.Y - xr), new Vector2(xCenter.X + xr, xCenter.Y + xr), xFg, 1.6f * scale);
            dl.AddLine(new Vector2(xCenter.X + xr, xCenter.Y - xr), new Vector2(xCenter.X - xr, xCenter.Y + xr), xFg, 1.6f * scale);

            // Tooltip on circle hover
            if (circleHovered)
            {
                ImGui.BeginTooltip();
                string ewarTag = (e.TargetPaintedTimer > 0f ? " [PNT]" : "") +
                                 (e.SensorDisruptedTimer > 0f ? " [DSR]" : "") +
                                 (e.EcmJammedTimer > 0f ? " [JAM]" : "");
                UiText($"{e.Name}{ewarTag} ({d:0.0} km)");
                if (maxTotalHp > 0f && e.Type != EntityType.Asteroid)
                    UiTextDisabled($"Shield {e.Shield:0}/{e.MaxShield:0}  |  Armor {e.Armor:0}/{e.MaxArmor:0}  |  Hull {e.Hull:0}/{e.MaxHull:0}");
                else if (e.Type == EntityType.Asteroid && e.MaxUnits > 0)
                    UiTextDisabled($"Ore remaining: {e.RemainingUnits:N0} / {e.MaxUnits:N0} units ({(int)(ringFrac * 100f)}%)");
                ImGui.EndTooltip();
            }

            // Compact centered labels below the circle
            float textTopY = center.Y + ringR + 5f * scale;
            string shortName = e.Name.Length > 11 ? e.Name[..10] + "…" : e.Name;
            var nameSz = ImGui.CalcTextSize(shortName);
            dl.AddText(new Vector2(center.X - nameSz.X * 0.5f, textTopY),
                isSel ? 0xFFFFFFFFu : 0xFFE4E4EAu, shortName);

            var statSz = ImGui.CalcTextSize(subStat);
            dl.AddText(new Vector2(center.X - statSz.X * 0.5f, textTopY + nameSz.Y + 1f * scale),
                subStatCol, subStat);

            string distStr = $"{d:0.0} km";
            var distSz = ImGui.CalcTextSize(distStr);
            dl.AddText(new Vector2(center.X - distSz.X * 0.5f, textTopY + nameSz.Y + statSz.Y + 2f * scale),
                0xFF8A8A96u, distStr);

            // Reserve layout box for this column
            ImGui.SetCursorScreenPos(cellOrigin);
            ImGui.Dummy(new Vector2(cellW, (textTopY - cellOrigin.Y) + nameSz.Y + statSz.Y + distSz.Y + 6f * scale));
            ImGui.EndGroup();
        }

        ImGui.End();
        ImGui.PopStyleVar(2);
    }

    private static void DrawLockedTargetEntityIcon(ImDrawListPtr dl, Vector2 c, float r, SpaceEntity e)
    {
        switch (e.Type)
        {
            case EntityType.Asteroid:
            {
                var oreVec = e.OreType.HasValue
                    ? HexToVec4(ResourceCatalog.Ore(e.OreType.Value).ColorHex)
                    : new Vector4(0.85f, 0.65f, 0.35f, 1f);
                uint mainCol = ImGui.ColorConvertFloat4ToU32(oreVec);
                uint lightCol = ImGui.ColorConvertFloat4ToU32(new Vector4(
                    Math.Min(1f, oreVec.X * 1.32f + 0.12f),
                    Math.Min(1f, oreVec.Y * 1.32f + 0.12f),
                    Math.Min(1f, oreVec.Z * 1.32f + 0.12f), 1f));
                uint darkCol = ImGui.ColorConvertFloat4ToU32(new Vector4(
                    oreVec.X * 0.55f, oreVec.Y * 0.55f, oreVec.Z * 0.55f, 1f));

                bool isIce = e.OreType is OreType.IceGlacier or OreType.IceClearicing or OreType.IceBlueGlaze or OreType.IceDarkGlaze;
                if (isIce)
                {
                    // Crystalline ice shard cluster
                    dl.AddTriangleFilled(
                        new Vector2(c.X, c.Y - r * 0.95f),
                        new Vector2(c.X - r * 0.45f, c.Y + r * 0.45f),
                        new Vector2(c.X + r * 0.45f, c.Y + r * 0.45f), mainCol);
                    dl.AddTriangleFilled(
                        new Vector2(c.X, c.Y - r * 0.95f),
                        new Vector2(c.X - r * 0.45f, c.Y + r * 0.45f),
                        new Vector2(c.X, c.Y + r * 0.25f), lightCol);
                    dl.AddTriangleFilled(
                        new Vector2(c.X - r * 0.68f, c.Y - r * 0.25f),
                        new Vector2(c.X - r * 0.82f, c.Y + r * 0.68f),
                        new Vector2(c.X - r * 0.12f, c.Y + r * 0.68f), darkCol);
                    dl.AddTriangleFilled(
                        new Vector2(c.X + r * 0.65f, c.Y - r * 0.18f),
                        new Vector2(c.X + r * 0.15f, c.Y + r * 0.68f),
                        new Vector2(c.X + r * 0.85f, c.Y + r * 0.62f), lightCol);
                }
                else
                {
                    // Faceted asteroid ore rock
                    var pts = new[]
                    {
                        new Vector2(c.X - r * 0.15f, c.Y - r * 0.88f),
                        new Vector2(c.X + r * 0.62f, c.Y - r * 0.55f),
                        new Vector2(c.X + r * 0.88f, c.Y + r * 0.12f),
                        new Vector2(c.X + r * 0.42f, c.Y + r * 0.82f),
                        new Vector2(c.X - r * 0.48f, c.Y + r * 0.74f),
                        new Vector2(c.X - r * 0.86f, c.Y + r * 0.08f),
                        new Vector2(c.X - r * 0.62f, c.Y - r * 0.58f)
                    };
                    dl.AddConvexPolyFilled(ref pts[0], pts.Length, mainCol);
                    // Upper-left lit facet
                    dl.AddTriangleFilled(pts[0], pts[6], new Vector2(c.X - r * 0.05f, c.Y - r * 0.05f), lightCol);
                    dl.AddTriangleFilled(pts[0], pts[1], new Vector2(c.X - r * 0.05f, c.Y - r * 0.05f), lightCol);
                    // Lower-right shadow facet
                    dl.AddTriangleFilled(pts[2], pts[3], new Vector2(c.X + r * 0.05f, c.Y + r * 0.15f), darkCol);
                    dl.AddTriangleFilled(pts[3], pts[4], new Vector2(c.X + r * 0.05f, c.Y + r * 0.15f), darkCol);
                    // Ore vein glints
                    dl.AddCircleFilled(new Vector2(c.X + r * 0.22f, c.Y - r * 0.28f), r * 0.11f, 0xDDFFFFFFu, 8);
                    dl.AddCircleFilled(new Vector2(c.X - r * 0.30f, c.Y + r * 0.18f), r * 0.09f, 0xAAFFFFFFu, 8);
                }
                break;
            }
            case EntityType.PirateRat:
            case EntityType.NpcMiner:
            case EntityType.NpcAlly:
            case EntityType.NpcTraffic:
            {
                uint hullCol = e.Type switch
                {
                    EntityType.PirateRat  => e.IsAlien ? 0xFF88FF44u : (e.IsGanker ? 0xFF2222FFu : 0xFF4A4AF0u),
                    EntityType.NpcMiner   => 0xFF3FB8FAu,
                    EntityType.NpcAlly    => 0xFFEED322u,
                    _                     => 0xFFB8A894u
                };
                uint accentCol = e.Type == EntityType.PirateRat ? 0xFF9999FFu : 0xFFFFFFFFu;
                uint glowCol = e.Type == EntityType.PirateRat ? 0xFF2080FFu : 0xFFFFD840u;

                if (e.IsDreadnought)
                {
                    // Heavy capital hull
                    dl.AddTriangleFilled(new Vector2(c.X, c.Y - r * 0.96f), new Vector2(c.X - r * 0.78f, c.Y + r * 0.45f), new Vector2(c.X + r * 0.78f, c.Y + r * 0.45f), hullCol);
                    dl.AddRectFilled(new Vector2(c.X - r * 0.56f, c.Y + r * 0.25f), new Vector2(c.X + r * 0.56f, c.Y + r * 0.75f), hullCol, 2f);
                    dl.AddLine(new Vector2(c.X, c.Y - r * 0.75f), new Vector2(c.X, c.Y + r * 0.55f), accentCol, 1.6f);
                    dl.AddCircleFilled(new Vector2(c.X - r * 0.30f, c.Y + r * 0.78f), r * 0.13f, glowCol, 8);
                    dl.AddCircleFilled(new Vector2(c.X + r * 0.30f, c.Y + r * 0.78f), r * 0.13f, glowCol, 8);
                }
                else if (e.IsAlien)
                {
                    // Twin-prong alien silhouette
                    dl.AddTriangleFilled(new Vector2(c.X - r * 0.42f, c.Y - r * 0.92f), new Vector2(c.X - r * 0.72f, c.Y + r * 0.52f), new Vector2(c.X, c.Y + r * 0.18f), hullCol);
                    dl.AddTriangleFilled(new Vector2(c.X + r * 0.42f, c.Y - r * 0.92f), new Vector2(c.X + r * 0.72f, c.Y + r * 0.52f), new Vector2(c.X, c.Y + r * 0.18f), hullCol);
                    dl.AddCircleFilled(new Vector2(c.X, c.Y + r * 0.28f), r * 0.22f, accentCol, 12);
                }
                else
                {
                    // Classic sleek spaceship silhouette pointing up
                    dl.AddTriangleFilled(new Vector2(c.X, c.Y - r * 0.95f), new Vector2(c.X - r * 0.34f, c.Y + r * 0.55f), new Vector2(c.X + r * 0.34f, c.Y + r * 0.55f), hullCol);
                    // Swept wings
                    dl.AddTriangleFilled(new Vector2(c.X - r * 0.22f, c.Y - r * 0.10f), new Vector2(c.X - r * 0.85f, c.Y + r * 0.62f), new Vector2(c.X - r * 0.22f, c.Y + r * 0.45f), hullCol);
                    dl.AddTriangleFilled(new Vector2(c.X + r * 0.22f, c.Y - r * 0.10f), new Vector2(c.X + r * 0.85f, c.Y + r * 0.62f), new Vector2(c.X + r * 0.22f, c.Y + r * 0.45f), hullCol);
                    // Cockpit & thruster glow
                    dl.AddTriangleFilled(new Vector2(c.X, c.Y - r * 0.42f), new Vector2(c.X - r * 0.12f, c.Y - r * 0.05f), new Vector2(c.X + r * 0.12f, c.Y - r * 0.05f), accentCol);
                    dl.AddCircleFilled(new Vector2(c.X, c.Y + r * 0.66f), r * 0.14f, glowCol, 8);
                }
                break;
            }
            case EntityType.WarpBubble:
                dl.AddCircle(c, r * 0.78f, 0xFFCC44FFu, 20, 1.8f);
                dl.AddCircle(c, r * 0.44f, 0xAAFF88FFu, 16, 1.3f);
                dl.AddCircleFilled(c, r * 0.16f, 0xFFFFCCFFu, 10);
                break;
            case EntityType.Wreck:
                dl.AddLine(new Vector2(c.X - r * 0.6f, c.Y - r * 0.5f), new Vector2(c.X + r * 0.6f, c.Y + r * 0.5f), 0xFF8899AAu, 2.4f);
                dl.AddLine(new Vector2(c.X + r * 0.5f, c.Y - r * 0.55f), new Vector2(c.X - r * 0.45f, c.Y + r * 0.55f), 0xFF667788u, 2.0f);
                dl.AddCircleFilled(c, r * 0.16f, 0xFF3FAAD4u, 8);
                break;
            case EntityType.Stash:
                dl.AddRectFilled(new Vector2(c.X - r * 0.52f, c.Y - r * 0.45f), new Vector2(c.X + r * 0.52f, c.Y + r * 0.45f), 0xFF33B5E5u, 3f);
                dl.AddLine(new Vector2(c.X - r * 0.52f, c.Y), new Vector2(c.X + r * 0.52f, c.Y), 0xFF141418u, 1.8f);
                dl.AddCircleFilled(c, r * 0.14f, 0xFFFFFFFFu, 8);
                break;
            case EntityType.Stargate:
            case EntityType.RiftExit:
                dl.AddCircle(c, r * 0.72f, 0xFFEED322u, 20, 2.4f);
                dl.AddCircleFilled(c, r * 0.34f, 0x66EED322u, 16);
                break;
            default:
                // Station / Beacon / Turret / Landmark diamond
                dl.AddQuadFilled(
                    new Vector2(c.X, c.Y - r * 0.78f),
                    new Vector2(c.X + r * 0.78f, c.Y),
                    new Vector2(c.X, c.Y + r * 0.78f),
                    new Vector2(c.X - r * 0.78f, c.Y), 0xFF2080F3u);
                dl.AddCircleFilled(c, r * 0.22f, 0xFFFFFFFFu, 10);
                break;
        }
    }

    private void DrawTopLeftBar(GameState s, float scale, int width, int height, float fps, string gpuName)
    {
        var sys = s.CurrentSystem;
        ImGui.SetNextWindowPos(new Vector2(14f * scale, 14f * scale), ImGuiCond.Always);
        ImGui.SetNextWindowBgAlpha(0.84f);
        ImGui.Begin("##TopLeftHud", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoBringToFrontOnFocus);

        // Small clickable Pilot Portrait (+ Wingman Portrait if hired) in top-left corner
        float hudPortSize = 26f * scale;
        DrawPortraitTile(s.PlayerPortraitId, hudPortSize, false, "hud_pilot_port", () => _engine.SetOverlay(ActiveOverlay.Settings));
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Click to edit Pilot Portrait & Wingman");
        if (s.WingmanHired)
        {
            ImGui.SameLine(0f, 4f * scale);
            DrawPortraitTile(s.WingmanPortraitId, hudPortSize, false, "hud_wm_port", () => _engine.SetOverlay(ActiveOverlay.Settings));
            if (ImGui.IsItemHovered()) ImGui.SetTooltip($"Wingman: {s.WingmanName} (Rank {s.WingmanLoyaltyRank}/10)");
        }
        ImGui.SameLine(0f, 8f * scale);

        UiTextColored(new Vector4(0.000f, 0.471f, 0.831f, 1f), "VOIDFORGE");
        ImGui.SameLine();
        var modeCol = s.GameplayMode switch
        {
            GameplayMode.Easy => new Vector4(0.22f, 0.88f, 0.96f, 1f),
            GameplayMode.Normal => new Vector4(0.22f, 0.90f, 0.45f, 1f),
            GameplayMode.Hard => new Vector4(0.98f, 0.65f, 0.20f, 1f),
            GameplayMode.Survivor => new Vector4(0.96f, 0.25f, 0.25f, 1f),
            _ => new Vector4(0.8f, 0.8f, 0.8f, 1f)
        };
        UiTextColored(modeCol, $"[{s.GameplayMode.ToString().ToUpperInvariant()}]");
        ImGui.SameLine();
        UiText($"|  {sys.Name}");
        ImGui.SameLine();
        var secCol = sys.SecurityBand switch
        {
            SecurityBand.HighSec => new Vector4(0.133f, 0.773f, 0.369f, 1f),
            SecurityBand.LowSec  => new Vector4(0.169f, 0.584f, 0.910f, 1f),
            _                    => new Vector4(0.937f, 0.267f, 0.267f, 1f)
        };
        UiTextColored(secCol, $"[{sys.SecurityBandLabel} {GameEngine.FormatSec(sys.Security)}]");
        ImGui.SameLine();
        int polRating = s.GetRegionStanding(sys.Region);
        var polCol = polRating < 0
            ? new Vector4(0.937f, 0.267f, 0.267f, 1f)
            : polRating == 0
                ? new Vector4(0.980f, 0.678f, 0.247f, 1f)
                : new Vector4(0.133f, 0.773f, 0.369f, 1f);
        UiTextColored(polCol, $"[POL {polRating:+0;-0;0}]");
        UiTextDisabled($"{sys.Region}  |  {width}x{height} @ {fps:0} FPS");

        UiTextColored(new Vector4(0.169f, 0.584f, 0.910f, 1f), $"{GameEngine.FormatCr(s.Credits)}");
        ImGui.SameLine();
        UiTextDisabled($"|  {s.ActiveShip.Name} ({s.ActiveShip.ClassLabel})  |");
        ImGui.SameLine();
        double holdUsed = s.OreHoldUsedM3();
        double holdCap = Math.Max(1.0, s.OreHoldCapacityM3());
        float holdPct = (float)Math.Clamp(holdUsed / holdCap, 0.0, 1.0);
        var holdCol = holdPct >= 0.98f
            ? new Vector4(0.96f, 0.28f, 0.28f, 1f)
            : holdPct >= 0.80f
                ? new Vector4(0.169f, 0.584f, 0.910f, 1f)
                : new Vector4(0.65f, 0.85f, 0.96f, 1f);
        UiTextColored(holdCol, holdPct >= 0.98f
            ? $"HOLD FULL: {holdUsed:0}/{holdCap:0} m3 (100%)"
            : $"Hold: {holdUsed:0.0}/{holdCap:0} m3 ({(int)(holdPct * 100)}%)");

        // Always allow F10 to open/close Settings even if HUD is heavily scaled
        if (ImGui.IsKeyPressed(ImGuiKey.F10, false))
        {
            _engine.SetOverlay(s.ActiveOverlay == ActiveOverlay.Settings ? ActiveOverlay.None : ActiveOverlay.Settings);
        }

        if (s.AutopilotActive && s.AutopilotRoute.Count > 0)
        {
            ImGui.Separator();
            string destName = GalaxyMap.SystemById.TryGetValue(s.AutopilotRoute[^1], out var d) ? d.Name : "";
            UiTextColored(new Vector4(0.22f, 0.74f, 0.97f, 1f), $"AUTOPILOT: {s.AutopilotRoute.Count} hop(s) -> {destName}");
            ImGui.SameLine();
            if (ImGui.SmallButton("CANCEL")) _engine.CancelAutopilot();
        }

        // Show active contract tracker pill if any contract is accepted
        int readyCnt = s.Contracts.Count(c => c.Accepted && c.Completed);
        int activeCnt = s.Contracts.Count(c => c.Accepted);
        var activeContract = s.Contracts.FirstOrDefault(c => c.Accepted && c.Completed) ?? s.Contracts.FirstOrDefault(c => c.Accepted);
        if (activeContract != null)
        {
            ImGui.Separator();
            var cCol = activeContract.Completed ? new Vector4(0.133f, 0.773f, 0.369f, 1f) : new Vector4(0.169f, 0.584f, 0.910f, 1f);
            string extra = activeCnt > 1 ? $" (+{activeCnt - 1} more)" : "";
            string status = activeContract.Completed
                ? $"CONTRACT READY ({readyCnt}): {activeContract.Title} — Claim in CONTRACTS"
                : $"CONTRACT: {activeContract.Title} ({activeContract.CurrentAmount:N0}/{activeContract.TargetAmount:N0}){extra}";
            UiTextColored(cCol, status);
        }

        ImGui.End();

        // Vertical Left-Side Navigation Rail (context-aware: Docked vs Undocked)
        DrawLeftNavRail(s, scale, height);
    }

    private void DrawLeftNavRail(GameState s, float scale, int height)
    {
        float railW = 108f * scale;
        float btnH = 28f * scale;
        var btnSize = new Vector2(railW - 16f * scale, btnH);

        ImGui.SetNextWindowPos(new Vector2(14f * scale, height * 0.46f), ImGuiCond.Always, new Vector2(0f, 0.5f));
        ImGui.SetNextWindowBgAlpha(0.86f);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0.094f, 0.094f, 0.094f, 0.72f));
        ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(0.000f, 0.471f, 0.831f, 1.00f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 10f * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(8f * scale, 8f * scale));
        ImGui.Begin("##LeftNavRail",
            ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.AlwaysAutoResize |
            ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoBringToFrontOnFocus);

        bool docked = s.FlightMode == FlightMode.Docked;
        UiTextColored(docked ? new Vector4(0.169f, 0.584f, 0.910f, 1f) : new Vector4(0.22f, 0.74f, 0.97f, 1f),
            docked ? "  DOCKED" : "  IN SPACE");
        ImGui.Separator();

        float glowPulse = 0.55f + 0.45f * MathF.Sin(_hudTime * 4.5f);
        var railDl = ImGui.GetWindowDrawList();
        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        int readyContracts = s.Contracts.Count(c => c.Accepted && c.Completed);
        bool needsAcceptContract = !s.Contracts.Any(c => c.Accepted) && s.Contracts.Count > 0;
        bool needsSkillTrain = s.ActiveTrainings.Count < s.MaxConcurrentSkillTrainings() &&
            ResourceCatalog.Skills.Any(sk => s.SkillLevels.GetValueOrDefault(sk.Type, 1) < 5 && !s.ActiveTrainings.Any(t => t.Skill == sk.Type));
        bool cargoNearlyFull = s.OreHoldCapacityM3() > 0 && (s.OreHoldUsedM3() / s.OreHoldCapacityM3()) >= 0.90;
        bool jobReady = s.ManufacturingJobs.Any(j => j.EndsAtMs <= nowMs);

        void DrawButtonGlow(Vector4 glowColor)
        {
            var rMin = ImGui.GetItemRectMin();
            var rMax = ImGui.GetItemRectMax();
            float pad1 = 1.5f * scale;
            float pad2 = 3.5f * scale;
            railDl.AddRect(
                new Vector2(rMin.X - pad2, rMin.Y - pad2),
                new Vector2(rMax.X + pad2, rMax.Y + pad2),
                ImGui.ColorConvertFloat4ToU32(new Vector4(glowColor.X, glowColor.Y, glowColor.Z, 0.28f * glowPulse)),
                7f * scale, ImDrawFlags.None, 2.5f * scale);
            railDl.AddRect(
                new Vector2(rMin.X - pad1, rMin.Y - pad1),
                new Vector2(rMax.X + pad1, rMax.Y + pad1),
                ImGui.ColorConvertFloat4ToU32(new Vector4(glowColor.X, glowColor.Y, glowColor.Z, 0.85f * glowPulse)),
                5f * scale, ImDrawFlags.None, 1.8f * scale);
        }

        void RailTab(string label, ActiveOverlay target, Vector4? attentionGlow = null)
        {
            bool active = s.ActiveOverlay == target;
            bool glowing = !active && attentionGlow.HasValue;
            if (active)
            {
                ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.000f, 0.471f, 0.831f, 1f));
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.169f, 0.584f, 0.910f, 1f));
                ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.07f, 0.07f, 0.08f, 1f));
            }
            else if (glowing)
            {
                var g = attentionGlow!.Value;
                ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(g.X * 0.28f, g.Y * 0.28f, g.Z * 0.28f, 0.95f));
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(g.X * 0.44f, g.Y * 0.44f, g.Z * 0.44f, 1f));
                ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.98f, 0.98f, 0.99f, 1f));
            }
            if (ImGui.Button(label, btnSize))
                _engine.SetOverlay(active ? ActiveOverlay.None : target);
            if (glowing) DrawButtonGlow(attentionGlow!.Value);
            if (active || glowing) ImGui.PopStyleColor(3);
        }

        Vector4? contractsGlow = readyContracts > 0
            ? new Vector4(0.133f, 0.85f, 0.42f, 1f)
            : (needsAcceptContract ? new Vector4(0.953f, 0.55f, 0.16f, 1f) : null);
        Vector4? skillsGlow = needsSkillTrain ? new Vector4(0.953f, 0.55f, 0.16f, 1f) : null;
        int fullMoons = s.MoonExtractors.Values.Count(e => e.MaxStorageUnits > 0 && e.StoredUnits >= e.MaxStorageUnits);
        Vector4? moonsGlow = fullMoons > 0 ? new Vector4(0.133f, 0.85f, 0.42f, 1f) : null;
        string moonsLbl = fullMoons > 0 ? $"MOONS ({fullMoons})" : "MOONS";
        double cargoRatio = s.OreHoldCapacityM3() > 0 ? Math.Clamp(s.OreHoldUsedM3() / s.OreHoldCapacityM3(), 0.0, 1.0) : 0.0;
        int cargoPctInt = (int)Math.Round(cargoRatio * 100.0);
        Vector4? cargoGlow = cargoNearlyFull ? new Vector4(0.96f, 0.40f, 0.18f, 1f) : null;
        string contractsLbl = readyContracts > 0 ? $"CONTRACTS ({readyContracts})" : "CONTRACTS";

        if (docked)
        {
            // Docked mode: Station Services & Undock first, then All Cargo & empire/planning tabs
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.000f, 0.471f, 0.831f, 1f));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.169f, 0.584f, 0.910f, 1f));
            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.07f, 0.07f, 0.08f, 1f));
            if (ImGui.Button("STATION", btnSize))
                _engine.SetOverlay(s.ActiveOverlay == ActiveOverlay.Station ? ActiveOverlay.None : ActiveOverlay.Station);
            if (jobReady && s.ActiveOverlay != ActiveOverlay.Station)
                DrawButtonGlow(new Vector4(0.133f, 0.85f, 0.42f, 1f));
            ImGui.PopStyleColor(3);

            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.08f, 0.34f, 0.18f, 1f));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.13f, 0.52f, 0.28f, 1f));
            if (ImGui.Button("UNDOCK", btnSize))
                _engine.Undock();
            ImGui.PopStyleColor(2);

            ImGui.Separator();
            // Docked Cargo button: opens full Assets & Inventory Manager (amber/station style)
            bool dockedCargoActive = s.ActiveOverlay == ActiveOverlay.Cargo;
            ImGui.PushStyleColor(ImGuiCol.Button, dockedCargoActive ? new Vector4(0.000f, 0.471f, 0.831f, 1f) : new Vector4(0.26f, 0.19f, 0.09f, 0.95f));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, dockedCargoActive ? new Vector4(0.169f, 0.584f, 0.910f, 1f) : new Vector4(0.38f, 0.27f, 0.12f, 1f));
            ImGui.PushStyleColor(ImGuiCol.Text, dockedCargoActive ? new Vector4(0.07f, 0.07f, 0.08f, 1f) : new Vector4(0.98f, 0.78f, 0.42f, 1f));
            if (ImGui.Button("ALL CARGO", btnSize))
                _engine.SetOverlay(dockedCargoActive ? ActiveOverlay.None : ActiveOverlay.Cargo);
            ImGui.PopStyleColor(3);

            RailTab(contractsLbl, ActiveOverlay.Contracts, contractsGlow);
            RailTab("SKILLS", ActiveOverlay.Skills, skillsGlow);
            RailTab("MINING", ActiveOverlay.MiningGuide);
            RailTab(moonsLbl, ActiveOverlay.Moons, moonsGlow);
            RailTab("SOV", ActiveOverlay.Conquest);
            RailTab("WEALTH", ActiveOverlay.Wealth);
            RailTab($"TROPHIES {s.UnlockedTrophyIds.Count}/{TrophyCatalog.All.Count}", ActiveOverlay.Trophies);
            RailTab("MAP", ActiveOverlay.StarMap);
        }
        else
        {
            // Undocked mode: Dock, Scan & Ship Cargo first, then navigation/empire tabs
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.000f, 0.471f, 0.831f, 1f));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.169f, 0.584f, 0.910f, 1f));
            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.07f, 0.07f, 0.08f, 1f));
            string dockLbl = s.IsInCitadelTether ? "DOCK" : "DOCK PORT";
            if (ImGui.Button(dockLbl, btnSize))
                _engine.DockAtCurrentStation();
            ImGui.PopStyleColor(3);

            if (ImGui.Button("SCAN", btnSize))
                _engine.TriggerSystemScan();

            // Undocked Cargo button: opens focused Ship Cargo Hold view (cyan/space style, or glowing alert when >=90% full)
            bool spaceCargoActive = s.ActiveOverlay == ActiveOverlay.Cargo;
            string spaceCargoLbl = cargoPctInt > 0 ? $"CARGO {cargoPctInt}%" : "SHIP CARGO";
            if (spaceCargoActive)
            {
                ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.14f, 0.62f, 0.86f, 1f));
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.22f, 0.74f, 0.97f, 1f));
                ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.06f, 0.07f, 0.09f, 1f));
            }
            else if (cargoNearlyFull)
            {
                ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.32f, 0.12f, 0.08f, 0.95f));
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.46f, 0.18f, 0.10f, 1f));
                ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.98f, 0.98f, 0.99f, 1f));
            }
            else
            {
                ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.08f, 0.22f, 0.30f, 0.95f));
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.12f, 0.32f, 0.44f, 1f));
                ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.56f, 0.88f, 1.0f, 1f));
            }
            if (ImGui.Button(spaceCargoLbl, btnSize))
                _engine.SetOverlay(spaceCargoActive ? ActiveOverlay.None : ActiveOverlay.Cargo);
            if (!spaceCargoActive && cargoGlow.HasValue) DrawButtonGlow(cargoGlow.Value);
            ImGui.PopStyleColor(3);
            ImGui.Separator();
            RailTab(contractsLbl, ActiveOverlay.Contracts, contractsGlow);
            RailTab("MAP", ActiveOverlay.StarMap);
            RailTab("MINING", ActiveOverlay.MiningGuide);
            RailTab("SKILLS", ActiveOverlay.Skills, skillsGlow);
            RailTab(moonsLbl, ActiveOverlay.Moons, moonsGlow);
            RailTab("SOV", ActiveOverlay.Conquest);
            RailTab("WEALTH", ActiveOverlay.Wealth);
            RailTab($"TROPHIES {s.UnlockedTrophyIds.Count}/{TrophyCatalog.All.Count}", ActiveOverlay.Trophies);
        }

        ImGui.Separator();
        RailTab("SETTINGS", ActiveOverlay.Settings);

        ImGui.End();
        ImGui.PopStyleVar(2);
        ImGui.PopStyleColor(2);
    }

    private void DrawTopCenterBanners(GameState s, int width, float scale)
    {
        float cx = width * 0.5f;
        float y = 14f * scale;
        bool warpLocked = s.FlightMode is FlightMode.Aligning or FlightMode.Warping or FlightMode.Jumping;

        if (s.InAlienSpace)
        {
            float pulse = 0.72f + 0.28f * MathF.Sin(_hudTime * 6f);
            ImGui.SetNextWindowPos(new Vector2(cx, y), ImGuiCond.Always, new Vector2(0.5f, 0f));
            ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0.06f, 0.24f * pulse, 0.16f, 0.94f));
            ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(0.20f, 0.96f, 0.60f, 1f));
            ImGui.Begin("##AlienBanner", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoMove);
            UiTextColored(new Vector4(0.32f, 1.0f, 0.68f, 1f),
                $"ALIEN XENORIFT — WAVE {s.AlienWaveNumber}  |  DO NOT GO AFK OR YOU WILL DIE!");
            ImGui.SameLine();
            if (OrangeSmallButton("APPROACH EXIT CONDUIT"))
            {
                _engine.InteractWithEntity("rift_exit_conduit");
            }
            ImGui.End();
            ImGui.PopStyleColor(2);
            y += 42f * scale;
        }

        if (!string.IsNullOrEmpty(s.DangerAlertText))
        {
            ImGui.SetNextWindowPos(new Vector2(cx, y), ImGuiCond.Always, new Vector2(0.5f, 0f));
            ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0.32f, 0.06f, 0.08f, 0.94f));
            ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(0.94f, 0.27f, 0.27f, 1f));
            ImGui.Begin("##DangerBanner", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoMove);
            UiTextColored(new Vector4(1f, 0.38f, 0.38f, 1f), s.DangerAlertText);
            if (s.InWarpBubble)
            {
                ImGui.SameLine();
                if (OrangeSmallButton("BURN OUT [B]##dangerburn"))
                {
                    _engine.BurnOutOfBubble();
                }
            }
            ImGui.End();
            ImGui.PopStyleColor(2);
            y += 42f * scale;
        }

        if (s.PlayerEcmJammedTimer > 0f || s.PlayerSensorDisruptedTimer > 0f || s.PlayerTargetPaintedTimer > 0f || s.PlayerEccmActiveTimer > 0f)
        {
            var tags = new List<string>();
            if (s.PlayerEcmJammedTimer > 0f) tags.Add($"ECM JAMMED ({s.PlayerEcmJammedTimer:0.0}s)");
            if (s.PlayerSensorDisruptedTimer > 0f) tags.Add($"DISRUPTED ({s.PlayerSensorDisruptedTimer:0.0}s)");
            if (s.PlayerTargetPaintedTimer > 0f) tags.Add($"PAINTED ({s.PlayerTargetPaintedTimer:0.0}s)");
            if (s.PlayerEccmActiveTimer > 0f) tags.Add($"ECCM ACTIVE ({s.PlayerEccmActiveTimer:0.0}s)");
            bool onlyEccm = s.PlayerEcmJammedTimer <= 0f && s.PlayerSensorDisruptedTimer <= 0f && s.PlayerTargetPaintedTimer <= 0f;
            ImGui.SetNextWindowPos(new Vector2(cx, y), ImGuiCond.Always, new Vector2(0.5f, 0f));
            ImGui.PushStyleColor(ImGuiCol.WindowBg, onlyEccm ? new Vector4(0.06f, 0.22f, 0.16f, 0.92f) : new Vector4(0.24f, 0.08f, 0.28f, 0.94f));
            ImGui.PushStyleColor(ImGuiCol.Border, onlyEccm ? new Vector4(0.18f, 0.85f, 0.55f, 1f) : new Vector4(0.85f, 0.32f, 0.95f, 1f));
            ImGui.Begin("##EwarBanner", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoMove);
            UiTextColored(onlyEccm ? new Vector4(0.25f, 0.95f, 0.65f, 1f) : new Vector4(0.96f, 0.55f, 1f, 1f), string.Join("  |  ", tags));
            ImGui.End();
            ImGui.PopStyleColor(2);
            y += 38f * scale;
        }

        if (s.FlightMode != FlightMode.Docked && s.OreHoldUsedM3() >= s.OreHoldCapacityM3() * 0.98)
        {
            float pulse = 0.78f + 0.22f * MathF.Sin(_hudTime * 6f);
            ImGui.SetNextWindowPos(new Vector2(cx, y), ImGuiCond.Always, new Vector2(0.5f, 0f));
            ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0.30f * pulse, 0.08f, 0.06f, 0.94f));
            ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(0.96f, 0.32f, 0.24f, 1f));
            ImGui.Begin("##HoldFullBanner", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoBringToFrontOnFocus);
            UiTextColored(new Vector4(1f, 0.42f, 0.35f, 1f),
                $"ORE HOLD FULL ({s.OreHoldUsedM3():0}/{s.OreHoldCapacityM3():0} m3) — RETURN TO STARPORT TO STORE & REFINE");
            ImGui.SameLine();
            if (warpLocked) ImGui.BeginDisabled();
            if (OrangeSmallButton("DOCK STARPORT##holdfull")) { _engine.DockAtCurrentStation(); }
            if (warpLocked) ImGui.EndDisabled();
            ImGui.End();
            ImGui.PopStyleColor(2);
            y += 42f * scale;
        }

        if (s.FlightMode is FlightMode.Aligning or FlightMode.Warping or FlightMode.Jumping)
        {
            ImGui.SetNextWindowPos(new Vector2(cx, y), ImGuiCond.Always, new Vector2(0.5f, 0f));
            ImGui.SetNextWindowBgAlpha(0.88f);
            ImGui.Begin("##WarpBanner", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoMove);
            if (s.FlightMode == FlightMode.Aligning)
            {
                UiTextColored(new Vector4(0.169f, 0.584f, 0.910f, 1f), $"ALIGNING -> {s.WarpTargetSiteName}");
                ImGui.ProgressBar(s.AlignProgress, new Vector2(280f * scale, 14f * scale), $"{(int)(s.AlignProgress * 100)}%");
                ImGui.SameLine();
                if (ImGui.SmallButton("ABORT")) _engine.CancelWarp();
            }
            else if (s.FlightMode == FlightMode.Warping)
            {
                string phase = s.WarpDestinationLoaded ? "DECELERATING" : (s.WarpDepartureOffset < 650f ? "ACCELERATING" : "CRUISING");
                UiTextColored(new Vector4(0.22f, 0.74f, 0.97f, 1f),
                    $"WARP DRIVE ACTIVE [{phase}] -> {s.WarpTargetSiteName}  ({s.WarpDistanceRemainingAu:0.1} AU @ {s.WarpCurrentSpeedAu:0.2} AU/s)");
                ImGui.ProgressBar(s.WarpProgress, new Vector2(360f * scale, 14f * scale), $"{(int)(s.WarpProgress * 100)}%");
            }
            else
            {
                string jPhase = s.JumpDestinationLoaded ? "EMERGING" : (s.JumpProgress < 0.42f ? "ENTERING PORTAL" : "HYPERSPACE");
                UiTextColored(new Vector4(0.22f, 0.74f, 0.97f, 1f), $"JUMP GATE TRANSIT [{jPhase}] -> {s.JumpTargetSystemName}");
                ImGui.ProgressBar(s.JumpProgress, new Vector2(320f * scale, 14f * scale), jPhase);
            }
            ImGui.End();
            y += 66f * scale;
        }

        if (s.FlightMode == FlightMode.Docked && s.ActiveOverlay == ActiveOverlay.None)
        {
            ImGui.SetNextWindowPos(new Vector2(cx, y), ImGuiCond.Always, new Vector2(0.5f, 0f));
            ImGui.SetNextWindowBgAlpha(0.90f);
            ImGui.Begin("##DockedBanner", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoMove);
            UiTextColored(new Vector4(0.169f, 0.584f, 0.910f, 1f), $"DOCKED AT {s.CurrentSystem.StationName ?? s.CurrentSiteName}");
            ImGui.SameLine();
            if (OrangeSmallButton("STATION SERVICES")) { _engine.SetOverlay(ActiveOverlay.Station); }
            ImGui.SameLine();
            if (OrangeSmallButton("UNDOCK")) { _engine.Undock(); }
            ImGui.End();
            y += 42f * scale;
        }

        var onGridGate = (s.FlightMode is not (FlightMode.Docked or FlightMode.Warping or FlightMode.Jumping))
            ? s.Entities.FirstOrDefault(e => e.Type == EntityType.Stargate && e.TargetSystemId != null)
            : null;

        if (s.GateCloakRemainingSec > 0f || s.IsInCitadelTether || onGridGate != null)
        {
            ImGui.SetNextWindowPos(new Vector2(cx, y), ImGuiCond.Always, new Vector2(0.5f, 0f));
            ImGui.SetNextWindowBgAlpha(0.84f);
            ImGui.Begin("##SafetyPill", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoMove);
            if (s.GateCloakRemainingSec > 0f)
                UiTextColored(new Vector4(0.22f, 0.74f, 0.97f, 1f), $"GATE CLOAK ACTIVE: {s.GateCloakRemainingSec:0.1}s");
            if (s.IsInCitadelTether)
            {
                UiTextColored(new Vector4(0.133f, 0.773f, 0.369f, 1f), "STARPORT SAFE TETHER ACTIVE (+18%/s SHIELD/ARMOR/CAP)");
                ImGui.SameLine();
                if (warpLocked) ImGui.BeginDisabled();
                if (OrangeSmallButton("DOCK##tether")) { _engine.DockAtCurrentStation(); }
                if (warpLocked) ImGui.EndDisabled();
            }
            if (onGridGate != null)
            {
                float gDist = GameEngine.Dist(s.ShipX, s.ShipY, s.ShipZ, onGridGate.X, onGridGate.Y, onGridGate.Z);
                UiTextColored(new Vector4(0.25f, 0.78f, 1.0f, 1f), $"{onGridGate.Name} ({gDist:0.0} km)");
                ImGui.SameLine();
                if (OrangeSmallButton("JUMP##gatebanner")) { _engine.JumpCurrentStargate(); }
            }
            ImGui.End();
        }
    }

    private void DrawOverviewPanel(GameState s, int width, int height, float scale)
    {
        float panelW = 340f * scale;
        float bottomReserve = MathF.Max(240f * scale, _lastModuleRackH + 34f * scale);
        float panelH = MathF.Max(180f * scale, MathF.Min(height - bottomReserve, 540f * scale));
        ImGui.SetNextWindowPos(new Vector2(width - panelW - 14f * scale, 14f * scale), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(panelW, panelH), ImGuiCond.Always);
        ImGui.SetNextWindowBgAlpha(0.90f);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, new Vector4(0.094f, 0.094f, 0.094f, 0.88f));
        ImGui.Begin("TACTICAL OVERVIEW", ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoBringToFrontOnFocus);

        if (ImGui.BeginTabBar("##OverviewTabs"))
        {
            if (ImGui.BeginTabItem("SPACE")) { _overviewTab = 0; ImGui.EndTabItem(); }
            if (ImGui.BeginTabItem("WARP SITES")) { _overviewTab = 1; ImGui.EndTabItem(); }
            ImGui.EndTabBar();
        }

        if (_overviewTab == 0)
        {
            if (s.FlightMode == FlightMode.Docked)
            {
                UiTextColored(new Vector4(0.169f, 0.584f, 0.910f, 1f), "DOCKED IN STARPORT HANGAR");
                if (OrangeSmallButton("STATION##ov")) { _engine.SetOverlay(ActiveOverlay.Station); }
                ImGui.SameLine();
                if (OrangeSmallButton("UNDOCK##ov")) { _engine.Undock(); }
                ImGui.Separator();
            }

            var filters = new (int Id, string Label)[] { (0, "ALL"), (1, "ORE"), (2, "HOSTILES"), (3, "NAV") };
            for (int fi = 0; fi < filters.Length; fi++)
            {
                if (fi > 0) ImGui.SameLine(0f, 4f * scale);
                bool activeF = _overviewFilter == filters[fi].Id;
                if (activeF)
                {
                    if (OrangeSmallButton($"{filters[fi].Label}##ovf{filters[fi].Id}")) _overviewFilter = filters[fi].Id;
                }
                else
                {
                    if (ImGui.SmallButton($"{filters[fi].Label}##ovf{filters[fi].Id}")) _overviewFilter = filters[fi].Id;
                }
            }
            ImGui.SameLine();
            UiTextDisabled("(Right-click row)");
            ImGui.Separator();

            ImGui.BeginChild("##SpaceList", Vector2.Zero, ImGuiChildFlags.None);
            var sorted = s.Entities
                .Where(e => _overviewFilter switch
                {
                    1 => e.Type == EntityType.Asteroid,
                    2 => e.Type is EntityType.PirateRat or EntityType.WarpBubble,
                    3 => e.Type is EntityType.Station or EntityType.Stargate or EntityType.Stash or EntityType.SovBeacon or EntityType.MoonNode or EntityType.Wreck or EntityType.RiftExit,
                    _ => true
                })
                .OrderBy(e => e.Type is EntityType.PirateRat or EntityType.WarpBubble ? 0 : e.Type is EntityType.Station or EntityType.Stargate or EntityType.RiftExit ? 1 : 2)
                .ThenBy(e => GameEngine.Dist(s.ShipX, s.ShipY, s.ShipZ, e.X, e.Y, e.Z))
                .ToList();
            float iconW = 18f * scale;
            float rowH = MathF.Max(ImGui.GetTextLineHeightWithSpacing(), 20f * scale);
            foreach (var e in sorted)
            {
                float d = GameEngine.Dist(s.ShipX, s.ShipY, s.ShipZ, e.X, e.Y, e.Z);
                bool isSel = s.SelectedEntityId == e.Id;
                bool isLock = s.LockedEntityIds.Contains(e.Id);
                string extra = e.Type == EntityType.Asteroid
                    ? $" ({e.RemainingUnits})"
                    : e.Type == EntityType.PirateRat
                        ? $" [{e.RoleTag}]" + (e.EcmJammedTimer > 0f ? " [JAM]" : (e.TargetPaintedTimer > 0f ? " [PNT]" : ""))
                        : (e.IsDreadnought ? " [CAP]" : "");
                var col = GetEntityColor(e);

                var rowStart = ImGui.GetCursorScreenPos();
                if (e.IsGanker)
                {
                    bool flashOn = ((int)(_hudTime * 5.0f) % 2) == 0;
                    uint bgFlash = flashOn ? 0x581818EEu : 0x241010AAu; // ABGR flashing red
                    ImGui.GetWindowDrawList().AddRectFilled(
                        rowStart,
                        new Vector2(rowStart.X + ImGui.GetContentRegionAvail().X, rowStart.Y + rowH),
                        bgFlash,
                        3f * scale);
                    col = flashOn ? new Vector4(1.0f, 0.18f, 0.18f, 1f) : new Vector4(0.88f, 0.06f, 0.06f, 1f);
                }
                ImGui.PushStyleColor(ImGuiCol.Text, col);
                if (ImGui.Selectable($"      {e.Name}{extra}  —  {d:0.0} km###{e.Id}", isSel, ImGuiSelectableFlags.None, new Vector2(0f, rowH)))
                    _engine.SelectEntity(e.Id);
                if (ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                {
                    if (e.Type is EntityType.Asteroid or EntityType.PirateRat or EntityType.WarpBubble)
                    {
                        _engine.FocusAllModulesAndDronesOnEntity(e.Id);
                        _engine.SetFlightMode(FlightMode.Orbit);
                    }
                    else
                    {
                        _engine.InteractWithEntity(e.Id);
                    }
                }
                ImGui.PopStyleColor();

                if (ImGui.BeginPopupContextItem($"ov_ent_{e.Id}"))
                {
                    _engine.SelectEntity(e.Id);
                    UiTextColored(new Vector4(0.169f, 0.584f, 0.910f, 1f), e.Name);
                    if (e.IsDreadnought)
                        UiTextColored(new Vector4(1f, 0.35f, 0.35f, 1f), "Capital Dreadnought (Glancing <10% dmg from sub-caps)");
                    else if (e.MaxShield + e.MaxArmor + e.MaxHull > 0)
                        UiTextDisabled($"S:{e.Shield:0}/{e.MaxShield:0}  A:{e.Armor:0}/{e.MaxArmor:0}  H:{e.Hull:0}/{e.MaxHull:0}");
                    ImGui.Separator();
                    if (ImGui.MenuItem(isLock ? "Unlock Target" : "Lock Target")) _engine.ToggleLockEntity(e.Id);
                    if (ImGui.MenuItem($"Orbit ({s.Settings.OrbitRangeKm:0} km)")) { _engine.SelectEntity(e.Id); _engine.SetFlightMode(FlightMode.Orbit); }
                    if (ImGui.BeginMenu("Orbit At..."))
                    {
                        foreach (float km in GameEngine.OrbitRangePresetsKm)
                        {
                            if (ImGui.MenuItem($"{km:0} km"))
                                _engine.OrbitEntityAtRange(e.Id, km);
                        }
                        ImGui.EndMenu();
                    }
                    if (ImGui.MenuItem("Approach")) { _engine.SelectEntity(e.Id); _engine.SetFlightMode(FlightMode.Approach); }
                    if (ImGui.MenuItem("Keep at Range")) { _engine.SelectEntity(e.Id); _engine.SetFlightMode(FlightMode.KeepAtRange); }
                    if (e.Type is EntityType.Station or EntityType.Stargate or EntityType.Wreck or EntityType.Stash or EntityType.SovBeacon or EntityType.MoonNode or EntityType.RiftExit)
                    {
                        string act = e.Type switch
                        {
                            EntityType.Station   => "Dock at Starport",
                            EntityType.Stargate  => "Jump Gate",
                            EntityType.Wreck     => "Loot Wreck",
                            EntityType.Stash     => "Crack Relic Vault",
                            EntityType.SovBeacon => "Claim Sovereignty",
                            EntityType.RiftExit  => "Extract from Xenorift",
                            _                    => "Open Moon Menu"
                        };
                        if (ImGui.MenuItem(act)) _engine.InteractWithEntity(e.Id);
                    }
                    ImGui.EndPopup();
                }

                var iconCenter = new Vector2(rowStart.X + iconW * 0.55f, rowStart.Y + rowH * 0.48f);
                DrawEntityIcon(ImGui.GetWindowDrawList(), iconCenter, 5.5f * scale, e.Type, col, isLock);
            }

            if (_overviewFilter is 0 or 3)
            {
                var offGridGates = s.WarpSites
                    .Where(w => w.Discovered && w.Type == WarpSiteType.Stargate && w.Id != s.CurrentSiteId)
                    .OrderBy(w => _engine.GetSiteDistanceAu(s, w))
                    .ToList();
                if (offGridGates.Count > 0)
                {
                    if (sorted.Count > 0) ImGui.Separator();
                    if (ImGui.BeginTable("##OffGridGatesTable", 2, ImGuiTableFlags.NoPadInnerX | ImGuiTableFlags.NoPadOuterX))
                    {
                        ImGui.TableSetupColumn("Gate", ImGuiTableColumnFlags.WidthStretch);
                        ImGui.TableSetupColumn("Action", ImGuiTableColumnFlags.WidthFixed, 52f * scale);
                        foreach (var gate in offGridGates)
                        {
                            float au = _engine.GetSiteDistanceAu(s, gate);
                            var gateCol = GetWarpSiteColor(WarpSiteType.Stargate);
                            ImGui.TableNextRow();
                            ImGui.TableSetColumnIndex(0);
                            var rowStart = ImGui.GetCursorScreenPos();

                            ImGui.PushStyleColor(ImGuiCol.Text, gateCol);
                            ImGui.Selectable($"      {gate.Name} — {au:0.1} AU###ovg_{gate.Id}", false, ImGuiSelectableFlags.AllowDoubleClick, new Vector2(0f, rowH));
                            if (ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                                _engine.WarpToSite(gate.Id, _warpDistanceKm);
                            ImGui.PopStyleColor();

                            if (ImGui.BeginPopupContextItem($"ov_gate_{gate.Id}"))
                            {
                                UiTextColored(new Vector4(0.169f, 0.584f, 0.910f, 1f), gate.Name);
                                UiTextDisabled($"{gate.Subtitle}  •  {au:0.1} AU");
                                ImGui.Separator();
                                if (ImGui.MenuItem("Warp To (0 km)")) _engine.WarpToSite(gate.Id, 0f);
                                if (ImGui.MenuItem("Warp To (15 km)")) _engine.WarpToSite(gate.Id, 15f);
                                if (ImGui.MenuItem("Warp To (35 km)")) _engine.WarpToSite(gate.Id, 35f);
                                if (ImGui.MenuItem("Warp To (50 km)")) _engine.WarpToSite(gate.Id, 50f);
                                ImGui.EndPopup();
                            }

                            var iconCenter = new Vector2(rowStart.X + iconW * 0.55f, rowStart.Y + rowH * 0.48f);
                            DrawWarpSiteIcon(ImGui.GetWindowDrawList(), iconCenter, 5.5f * scale, WarpSiteType.Stargate, gateCol);

                            ImGui.TableSetColumnIndex(1);
                            if (OrangeSmallButton($"WARP##ovg_{gate.Id}"))
                                _engine.WarpToSite(gate.Id, _warpDistanceKm);
                        }
                        ImGui.EndTable();
                    }
                }
            }
            ImGui.EndChild();
        }
        else
        {
            // Warp-To Distance Selector (0 / 10 / 30 / 50 km)
            UiTextDisabled("Warp Distance:");
            float[] ranges = { 0f, 10f, 30f, 50f };
            foreach (float r in ranges)
            {
                ImGui.SameLine();
                bool active = MathF.Abs(_warpDistanceKm - r) < 0.1f;
                if (active)
                {
                    if (OrangeSmallButton($"{r:0}km##wr{r:0}")) _warpDistanceKm = r;
                }
                else
                {
                    if (ImGui.SmallButton($"{r:0}km##wr{r:0}")) _warpDistanceKm = r;
                }
            }
            ImGui.Separator();

            ImGui.BeginChild("##WarpList", Vector2.Zero, ImGuiChildFlags.None);
            foreach (var site in s.WarpSites.Where(w => w.Discovered).ToList())
            {
                bool here = site.Id == s.CurrentSiteId;
                float au = _engine.GetSiteDistanceAu(s, site);
                var siteCol = GetWarpSiteColor(site.Type);
                var linePos = ImGui.GetCursorScreenPos();
                float lineH = ImGui.GetTextLineHeight();
                DrawWarpSiteIcon(ImGui.GetWindowDrawList(), new Vector2(linePos.X + 8f * scale, linePos.Y + lineH * 0.52f), 5.5f * scale, site.Type, siteCol);
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 20f * scale);
                ImGui.PushStyleColor(ImGuiCol.Text, here ? new Vector4(0.20f, 0.85f, 0.45f, 1f) : new Vector4(0.96f, 0.96f, 0.96f, 1f));
                ImGui.Selectable($"{site.Name}##wsel_{site.Id}", here, ImGuiSelectableFlags.AllowDoubleClick);
                ImGui.PopStyleColor();
                if (!here && ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                    _engine.WarpToSite(site.Id, _warpDistanceKm);
                if (ImGui.BeginPopupContextItem($"ov_site_{site.Id}"))
                {
                    UiTextColored(new Vector4(0.169f, 0.584f, 0.910f, 1f), site.Name);
                    ImGui.Separator();
                    if (!here)
                    {
                        if (ImGui.MenuItem("Warp To (0 km)")) _engine.WarpToSite(site.Id, 0f);
                        if (ImGui.MenuItem("Warp To (15 km)")) _engine.WarpToSite(site.Id, 15f);
                        if (ImGui.MenuItem("Warp To (35 km)")) _engine.WarpToSite(site.Id, 35f);
                        if (ImGui.MenuItem("Warp To (50 km)")) _engine.WarpToSite(site.Id, 50f);
                    }
                    else if (site.Type == WarpSiteType.Station)
                    {
                        if (s.FlightMode == FlightMode.Docked && ImGui.MenuItem("Undock")) _engine.Undock();
                        else if (s.FlightMode != FlightMode.Docked && ImGui.MenuItem("Dock at Starport")) _engine.DockAtCurrentStation();
                    }
                    else if (site.Type == WarpSiteType.Stargate)
                    {
                        if (ImGui.MenuItem("Jump Gate")) _engine.JumpCurrentStargate();
                    }
                    ImGui.EndPopup();
                }

                UiTextDisabled(here ? $"{site.Subtitle}  •  ON GRID" : $"{site.Subtitle}  •  {au:0.1} AU");
                if (!here)
                {
                    string lbl = _warpDistanceKm > 0.5f ? $"WARP ({_warpDistanceKm:0}km)##{site.Id}" : $"WARP##{site.Id}";
                    if (OrangeSmallButton(lbl)) { _engine.WarpToSite(site.Id, _warpDistanceKm); }
                }
                else if (site.Type == WarpSiteType.Station)
                {
                    if (s.FlightMode == FlightMode.Docked)
                    {
                        UiTextColored(new Vector4(0.169f, 0.584f, 0.910f, 1f), "DOCKED");
                        ImGui.SameLine();
                        if (OrangeSmallButton($"STATION##ws_{site.Id}")) { _engine.SetOverlay(ActiveOverlay.Station); }
                        ImGui.SameLine();
                        if (ImGui.SmallButton($"UNDOCK##ws_{site.Id}")) { _engine.Undock(); }
                    }
                    else
                    {
                        UiTextColored(new Vector4(0.20f, 0.85f, 0.45f, 1f), "ON GRID");
                        ImGui.SameLine();
                        if (OrangeSmallButton($"DOCK##ws_{site.Id}")) { _engine.DockAtCurrentStation(); }
                    }
                }
                else if (site.Type == WarpSiteType.Stargate)
                {
                    UiTextColored(new Vector4(0.25f, 0.78f, 1.0f, 1f), "ON GRID");
                    ImGui.SameLine();
                    if (OrangeSmallButton($"JUMP##ws_{site.Id}")) { _engine.JumpCurrentStargate(); }
                }
                else
                {
                    UiTextColored(new Vector4(0.20f, 0.85f, 0.45f, 1f), "ON GRID");
                }
                ImGui.Separator();
            }
            ImGui.EndChild();
        }

        ImGui.End();
        ImGui.PopStyleColor();
    }

    private void DrawShipWheel(GameState s, int width, int height, float scale)
    {
        float cx = width * 0.5f;
        float barTotalW = 460f * scale;

        ImGui.SetNextWindowPos(new Vector2(cx, height - 12f * scale), ImGuiCond.Always, new Vector2(0.5f, 1f));
        ImGui.SetNextWindowBgAlpha(0.88f);
        ImGui.Begin("##FlightBar", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoBringToFrontOnFocus);

        // Row 1: Radial Semicircular Shield / Armor / Hull Gauge + Telemetry Strip
        float shdPct = Math.Clamp(s.Shield / Math.Max(1f, s.MaxShield), 0f, 1f);
        float armPct = Math.Clamp(s.Armor / Math.Max(1f, s.MaxArmor), 0f, 1f);
        float hulPct = Math.Clamp(s.Hull / Math.Max(1f, s.MaxHull), 0f, 1f);
        float capPct = Math.Clamp(s.Capacitor / Math.Max(1f, s.MaxCapacitor), 0f, 1f);

        float dialR = 30f * scale;
        var dialOrigin = ImGui.GetCursorScreenPos();
        var dialCenter = new Vector2(dialOrigin.X + dialR + 6f * scale, dialOrigin.Y + dialR + 4f * scale);
        var wdl = ImGui.GetWindowDrawList();
        float startA = MathF.PI;
        float spanA = MathF.PI;
        void DrawArc(float radius, float pct, uint fgCol, uint bgCol, float thick)
        {
            wdl.PathArcTo(dialCenter, radius, startA, startA + spanA, 28);
            wdl.PathStroke(bgCol, ImDrawFlags.None, thick);
            if (pct > 0.01f)
            {
                wdl.PathArcTo(dialCenter, radius, startA, startA + spanA * pct, 28);
                wdl.PathStroke(fgCol, ImDrawFlags.None, thick);
            }
        }
        DrawArc(dialR, shdPct, 0xFFF8BD38u, 0x4438BDF8u, 4.5f * scale);        // Shield cyan
        DrawArc(dialR - 6.5f * scale, armPct, 0xFF3FADFAu, 0x44FAAD3Fu, 4.0f * scale); // Armor amber
        DrawArc(dialR - 13f * scale, hulPct, 0xFF4444EFu, 0x44EF4444u, 4.0f * scale);  // Hull red
        ImGui.Dummy(new Vector2(dialR * 2f + 12f * scale, dialR + 8f * scale));
        ImGui.SameLine(0f, 10f * scale);

        ImGui.BeginGroup();
        string spd = s.FlightMode == FlightMode.Warping ? $"{s.WarpCurrentSpeedAu:0.1} AU/s" : $"{s.ShipSpeedMs:0} m/s  •  {s.FlightMode}";
        UiTextColored(new Vector4(0.96f, 0.96f, 0.98f, 1f),
            $"SHD {(int)(shdPct * 100)}%   ARM {(int)(armPct * 100)}%   HUL {(int)(hulPct * 100)}%   |   {spd}");
        // 10-cell Capacitor strip
        float cellW = 24f * scale;
        float cellH = 8f * scale;
        var capPos = ImGui.GetCursorScreenPos();
        int litCells = (int)MathF.Round(capPct * 10f);
        for (int ci = 0; ci < 10; ci++)
        {
            var c0 = new Vector2(capPos.X + ci * (cellW + 3f * scale), capPos.Y);
            var c1 = new Vector2(c0.X + cellW, c0.Y + cellH);
            wdl.AddRectFilled(c0, c1, ci < litCells ? 0xFFD47800u : 0x5525364Du, 2f * scale);
        }
        ImGui.Dummy(new Vector2(10f * (cellW + 3f * scale), cellH + 2f * scale));
        ImGui.SameLine(0f, 8f * scale);
        UiTextColored(new Vector4(0.000f, 0.471f, 0.831f, 1f), $"CAP {(int)(capPct * 100)}%");
        ImGui.EndGroup();

        // Row 2: Prominent Ore Hold progress bar
        double holdUsed = s.OreHoldUsedM3();
        double holdCap = Math.Max(1.0, s.OreHoldCapacityM3());
        float holdPct = (float)Math.Clamp(holdUsed / holdCap, 0.0, 1.0);
        bool holdFull = holdPct >= 0.98f;
        var barCol = holdFull
            ? new Vector4(0.94f, 0.24f, 0.24f, 1f)
            : holdPct >= 0.80f
                ? new Vector4(0.98f, 0.68f, 0.22f, 1f)
                : new Vector4(0.000f, 0.471f, 0.831f, 1f);
        ImGui.PushStyleColor(ImGuiCol.PlotHistogram, barCol);
        string holdLabel = holdFull
            ? $"ORE HOLD FULL: {holdUsed:0} / {holdCap:0} m3 (100%)"
            : $"ORE HOLD: {holdUsed:0.0} / {holdCap:0} m3 ({(int)(holdPct * 100)}%)";
        ImGui.ProgressBar(holdPct, new Vector2(holdFull ? barTotalW - 68f * scale : barTotalW, 16f * scale), holdLabel);
        ImGui.PopStyleColor();
        if (holdFull)
        {
            ImGui.SameLine();
            if (OrangeSmallButton("DOCK##barhold")) { _engine.DockAtCurrentStation(); }
        }

        // Row 3: Flight & Drone Controls
        if (ImGui.SmallButton("STOP")) { _engine.SetFlightMode(FlightMode.Idle); }
        ImGui.SameLine();
        if (OrangeSmallButton("FWD [F]")) { _engine.BurnForward(); }
        ImGui.SameLine();
        if (ImGui.SmallButton($"ORBIT {s.Settings.OrbitRangeKm:0}km##hud")) { _engine.SetFlightMode(FlightMode.Orbit); }
        ImGui.SameLine(0f, 2f);
        if (ImGui.SmallButton("-##orbhud")) { _engine.StepOrbitRange(-1); }
        ImGui.SameLine(0f, 2f);
        if (ImGui.SmallButton("+##orbhud")) { _engine.StepOrbitRange(1); }
        ImGui.SameLine();
        if (ImGui.SmallButton("APPR")) { _engine.SetFlightMode(FlightMode.Approach); }
        ImGui.SameLine();
        if (ImGui.SmallButton("KEEP")) { _engine.SetFlightMode(FlightMode.KeepAtRange); }
        ImGui.SameLine();
        if (ImGui.SmallButton(s.DronesDeployed ? $"DRN ON ({s.ActiveShip.DroneBandwidth})" : "DRN OFF"))
        {
            _engine.ToggleDrones();
        }
        ImGui.End();
    }

    private void DrawModuleRack(GameState s, int width, int height, float scale)
    {
        ImGui.SetNextWindowPos(new Vector2(width - 14f * scale, height - 14f * scale), ImGuiCond.Always, new Vector2(1f, 1f));
        ImGui.SetNextWindowBgAlpha(0.76f);
        ImGui.Begin("##ModuleRack", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoBringToFrontOnFocus);

        UiTextColored(new Vector4(0.000f, 0.471f, 0.831f, 1f), "MODULES");
        if (s.Modules.Any(m => m.Active))
        {
            ImGui.SameLine();
            if (ImGui.SmallButton("ALL OFF##modoff"))
            {
                _engine.DeactivateAllModules();
            }
        }
        if (_engine.HasRiftDriveFitted(s) && !s.InAlienSpace)
        {
            ImGui.SameLine();
            if (OrangeSmallButton("XENORIFT##enterrift"))
            {
                _engine.RequestEnterAlienSpace();
            }
            if (ImGui.IsItemHovered())
                UiTooltip("Enter Alien Space (Xenorift) for huge Xenocrystal & XenoCore loot. Going AFK will kill you!");
        }

        var slotsByType = new (ModuleSlotType Slot, string Tag)[]
        {
            (ModuleSlotType.High, "HI"),
            (ModuleSlotType.Mid,  "MD"),
            (ModuleSlotType.Low,  "LO")
        };

        float sockSize = 48f * scale;
        var dl = ImGui.GetWindowDrawList();
        bool mouseLeftDown = ImGui.IsMouseDown(ImGuiMouseButton.Left);
        var mousePos = ImGui.GetMousePos();
        bool suppressClickThisFrame = false;

        if (_modPressSlotIndex >= 0)
        {
            if (!mouseLeftDown)
            {
                if (_modDragging) suppressClickThisFrame = true;
                _modPressSlotIndex = -1;
                _modDragging = false;
            }
            else if (!_modDragging && (_hudTime - _modPressStartTime) >= ModLongPressSec)
            {
                _modDragging = true;
            }
        }

        ModuleDef? draggedDef = null;

        foreach (var (slotType, tag) in slotsByType)
        {
            var rowMods = new List<(FittedModuleState State, ModuleDef Def)>();
            foreach (var m in s.Modules)
            {
                if (GameCatalog.ModuleById.TryGetValue(m.ModuleId, out var def) && def.Slot == slotType)
                    rowMods.Add((m, def));
            }
            if (rowMods.Count == 0) continue;

            // Subtle vertical slot-bank tag (HI / MD / LO)
            var rowOrigin = ImGui.GetCursorScreenPos();
            var tagSize = ImGui.CalcTextSize(tag);
            dl.AddText(new Vector2(rowOrigin.X, rowOrigin.Y + (sockSize - tagSize.Y) * 0.5f), 0x889999A6, tag);
            ImGui.Dummy(new Vector2(22f * scale, sockSize));

            foreach (var (m, def) in rowMods)
            {
                ImGui.SameLine(0f, 8f * scale);
                var p0 = ImGui.GetCursorScreenPos();
                bool isPassive = def.CycleSeconds <= 0f;
                bool isActive = m.Active && !isPassive;

                bool clicked = ImGui.InvisibleButton($"###mod{m.SlotIndex}", new Vector2(sockSize, sockSize));
                bool hovered = ImGui.IsItemHovered();

                if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                {
                    _modPressSlotIndex = m.SlotIndex;
                    _modPressSlotType = slotType;
                    _modPressStartTime = _hudTime;
                    _modDragging = false;
                }

                if (_modDragging && _modPressSlotType == slotType && m.SlotIndex != _modPressSlotIndex)
                {
                    bool mouseInSlot = mousePos.X >= p0.X && mousePos.X <= p0.X + sockSize &&
                                       mousePos.Y >= p0.Y - 8f * scale && mousePos.Y <= p0.Y + sockSize + 8f * scale;
                    if (mouseInSlot)
                    {
                        int targetSlot = m.SlotIndex;
                        _engine.ReorderModule(_modPressSlotIndex, targetSlot);
                        _modPressSlotIndex = targetSlot;
                    }
                }

                if (clicked && !suppressClickThisFrame && !_modDragging)
                {
                    if (def.Category == ModuleCategory.RiftDrive && !s.InAlienSpace)
                    {
                        _engine.RequestEnterAlienSpace();
                    }
                    else if (!isPassive)
                    {
                        _engine.ToggleModule(m.SlotIndex);
                    }
                }
                if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                {
                    _inspectedModuleId = def.Id;
                    _inspectedModuleSlotIndex = m.SlotIndex;
                    _inspectedModulePos = ImGui.GetMousePos();
                }

                bool isBeingDragged = _modDragging && _modPressSlotIndex == m.SlotIndex;
                if (isBeingDragged) draggedDef = def;

                var center = new Vector2(p0.X + sockSize * 0.5f, p0.Y + sockSize * 0.5f);
                float rOuter = sockSize * 0.46f;
                var accentVec = GetModuleAccentColor(def.Category);
                uint accentCol = ImGui.ColorConvertFloat4ToU32(accentVec);
                uint accentSoft = ImGui.ColorConvertFloat4ToU32(new Vector4(accentVec.X, accentVec.Y, accentVec.Z, 0.24f));

                // Socket housing (octagonal for passives, sleek circular bezel for active modules)
                uint fillCol = isActive
                    ? ImGui.ColorConvertFloat4ToU32(new Vector4(accentVec.X * 0.24f + 0.05f, accentVec.Y * 0.24f + 0.05f, accentVec.Z * 0.24f + 0.06f, 0.96f))
                    : hovered && !isPassive ? 0xF01C1C22 : 0xE60D0D11;
                uint bezelCol = isBeingDragged ? 0xFFD47800 : (isActive ? accentCol : (hovered && !isPassive ? 0xFF71717A : 0xFF2E2E36));

                if (isPassive)
                {
                    dl.AddNgonFilled(center, rOuter, 0xCC0C0C10, 8);
                    dl.AddNgon(center, rOuter, isBeingDragged ? 0xFFD47800 : 0xFF2B2B33, 8, (isBeingDragged ? 2.4f : 1.5f) * scale);
                }
                else
                {
                    dl.AddCircleFilled(center, rOuter, fillCol, 32);
                    dl.AddCircle(center, rOuter, bezelCol, 32, (isBeingDragged ? 2.4f : (isActive ? 1.8f : 1.5f)) * scale);
                    dl.AddCircle(center, rOuter - 3.2f * scale, isActive ? accentSoft : 0x5522222A, 28, 1.0f * scale);
                }

                // Active animated radial cycle sweep around the outer rim (EVE-inspired)
                if (isActive)
                {
                    float startA = -MathF.PI * 0.5f;
                    float sweep = Math.Clamp(m.CycleProgress, 0.04f, 1f) * MathF.PI * 2f;
                    dl.PathArcTo(center, rOuter + 1.5f * scale, startA, startA + sweep, 28);
                    dl.PathStroke(accentCol, ImDrawFlags.None, 3.0f * scale);

                    // Subtle pulse halo
                    float pulse = 0.25f + 0.20f * MathF.Sin(_hudTime * 5f + m.SlotIndex);
                    dl.AddCircle(center, rOuter + 3.2f * scale,
                        ImGui.ColorConvertFloat4ToU32(new Vector4(accentVec.X, accentVec.Y, accentVec.Z, pulse)), 28, 1.2f * scale);
                }

                // Custom vector icon representing the actual fitted module
                var iconCol = isPassive
                    ? new Vector4(accentVec.X * 0.72f, accentVec.Y * 0.72f, accentVec.Z * 0.72f, 0.85f)
                    : isActive
                        ? new Vector4(Math.Min(1f, accentVec.X * 1.18f), Math.Min(1f, accentVec.Y * 1.18f), Math.Min(1f, accentVec.Z * 1.18f), 1f)
                        : new Vector4(0.76f, 0.78f, 0.84f, 0.92f);
                DrawModuleIcon(dl, center, rOuter * 0.56f, def.Category, iconCol, scale);

                // Crisp keybind badge (F1..F8) on clickable slots
                if (!isPassive && m.SlotIndex < 8)
                {
                    string fk = $"F{m.SlotIndex + 1}";
                    var fkSz = ImGui.CalcTextSize(fk);
                    var bPos = new Vector2(p0.X + sockSize - fkSz.X * 0.75f - 2f * scale, p0.Y + sockSize - fkSz.Y * 0.78f - 1f * scale);
                    dl.AddText(ImGui.GetFont(), ImGui.GetFontSize() * 0.68f, bPos, isActive ? 0xFFF5F4F4 : 0xAA888896, fk);
                }
            }
        }

        if (_modDragging && draggedDef != null)
        {
            var fg = ImGui.GetForegroundDrawList();
            float rGhost = sockSize * 0.44f;
            var accentVec = GetModuleAccentColor(draggedDef.Category);
            fg.AddCircleFilled(mousePos, rGhost, 0xD8141418, 32);
            fg.AddCircle(mousePos, rGhost, 0xFFD47800, 32, 2.2f * scale);
            DrawModuleIcon(fg, mousePos, rGhost * 0.56f, draggedDef.Category, accentVec, scale);
        }

        _lastModuleRackH = ImGui.GetWindowSize().Y;
        ImGui.End();
    }

    private static Vector4 GetModuleAccentColor(ModuleCategory cat) => cat switch
    {
        ModuleCategory.MiningLaser     => new Vector4(0.20f, 0.90f, 0.70f, 1f),
        ModuleCategory.StripMiner      => new Vector4(0.98f, 0.56f, 0.14f, 1f),
        ModuleCategory.IceHarvesting   => new Vector4(0.40f, 0.88f, 1.00f, 1f),
        ModuleCategory.Turret          => new Vector4(0.96f, 0.30f, 0.26f, 1f),
        ModuleCategory.Missile         => new Vector4(0.98f, 0.44f, 0.18f, 1f),
        ModuleCategory.ShieldBooster   => new Vector4(0.24f, 0.78f, 1.00f, 1f),
        ModuleCategory.ArmorRepairer   => new Vector4(0.20f, 0.86f, 0.46f, 1f),
        ModuleCategory.Afterburner     => new Vector4(0.98f, 0.64f, 0.20f, 1f),
        ModuleCategory.Microwarpdrive  => new Vector4(0.30f, 0.84f, 1.00f, 1f),
        ModuleCategory.CapBattery      => new Vector4(0.98f, 0.80f, 0.24f, 1f),
        ModuleCategory.StashAnalyzer   => new Vector4(0.76f, 0.48f, 1.00f, 1f),
        ModuleCategory.MiningUpgrade   => new Vector4(0.94f, 0.66f, 0.24f, 1f),
        ModuleCategory.WeaponUpgrade   => new Vector4(0.94f, 0.36f, 0.30f, 1f),
        ModuleCategory.WarpStabilizer  => new Vector4(0.32f, 0.82f, 0.86f, 1f),
        ModuleCategory.BastionCore     => new Vector4(1.00f, 0.62f, 0.18f, 1f),
        ModuleCategory.SectorClaimLink => new Vector4(0.98f, 0.72f, 0.22f, 1f),
        ModuleCategory.AutoLoot        => new Vector4(0.22f, 0.85f, 0.96f, 1f),
        ModuleCategory.RiftDrive       => new Vector4(0.18f, 0.96f, 0.62f, 1f),
        ModuleCategory.JumpPortalDrive => new Vector4(0.85f, 0.36f, 1.00f, 1f),
        ModuleCategory.TargetPainter   => new Vector4(1.00f, 0.36f, 0.66f, 1f),
        ModuleCategory.SensorDisruptor => new Vector4(1.00f, 0.42f, 0.29f, 1f),
        ModuleCategory.EcmJammer       => new Vector4(0.72f, 0.42f, 1.00f, 1f),
        ModuleCategory.EccmArray       => new Vector4(0.30f, 0.90f, 0.78f, 1f),
        ModuleCategory.ShieldSiphon    => new Vector4(0.20f, 0.88f, 1.00f, 1f),
        _                              => new Vector4(0.85f, 0.85f, 0.90f, 1f)
    };

    private static void DrawModuleIcon(ImDrawListPtr dl, Vector2 c, float r, ModuleCategory cat, Vector4 colVec, float scale)
    {
        uint col = ImGui.ColorConvertFloat4ToU32(colVec);
        uint dim = ImGui.ColorConvertFloat4ToU32(new Vector4(colVec.X, colVec.Y, colVec.Z, 0.35f));
        float t = MathF.Max(1.5f, 1.6f * scale);

        switch (cat)
        {
            case ModuleCategory.MiningLaser:
                // Classic pickaxe: diagonal handle + curved twin-point head
                dl.AddLine(new Vector2(c.X - r * 0.72f, c.Y + r * 0.72f), new Vector2(c.X + r * 0.38f, c.Y - r * 0.38f), col, t * 1.45f);
                dl.AddLine(new Vector2(c.X - r * 0.22f, c.Y - r * 0.78f), new Vector2(c.X + r * 0.42f, c.Y - r * 0.42f), col, t * 1.65f);
                dl.AddLine(new Vector2(c.X + r * 0.42f, c.Y - r * 0.42f), new Vector2(c.X + r * 0.78f, c.Y + r * 0.22f), col, t * 1.65f);
                dl.AddCircleFilled(new Vector2(c.X + r * 0.34f, c.Y - r * 0.34f), r * 0.16f, col, 8);
                break;

            case ModuleCategory.StripMiner:
                // Heavy industrial drill / auger pointing down-right
                dl.AddRectFilled(new Vector2(c.X - r * 0.85f, c.Y - r * 0.42f), new Vector2(c.X - r * 0.22f, c.Y + r * 0.42f), col, 2f);
                dl.AddTriangleFilled(
                    new Vector2(c.X - r * 0.18f, c.Y - r * 0.38f),
                    new Vector2(c.X - r * 0.18f, c.Y + r * 0.38f),
                    new Vector2(c.X + r * 0.90f, c.Y), dim);
                dl.AddTriangle(
                    new Vector2(c.X - r * 0.18f, c.Y - r * 0.38f),
                    new Vector2(c.X - r * 0.18f, c.Y + r * 0.38f),
                    new Vector2(c.X + r * 0.90f, c.Y), col, t * 1.15f);
                // Auger spiral flutes
                dl.AddLine(new Vector2(c.X + r * 0.04f, c.Y - r * 0.28f), new Vector2(c.X + r * 0.18f, c.Y + r * 0.24f), col, t * 1.1f);
                dl.AddLine(new Vector2(c.X + r * 0.34f, c.Y - r * 0.18f), new Vector2(c.X + r * 0.46f, c.Y + r * 0.15f), col, t * 1.1f);
                break;

            case ModuleCategory.IceHarvesting:
                // 6-pointed snowflake
                for (int i = 0; i < 3; i++)
                {
                    float a = i * MathF.PI / 3f;
                    float dx = MathF.Cos(a) * r * 0.86f;
                    float dy = MathF.Sin(a) * r * 0.86f;
                    dl.AddLine(new Vector2(c.X - dx, c.Y - dy), new Vector2(c.X + dx, c.Y + dy), col, t * 1.1f);
                }
                for (int i = 0; i < 6; i++)
                {
                    float a = i * MathF.PI / 3f;
                    var tip = new Vector2(c.X + MathF.Cos(a) * r * 0.56f, c.Y + MathF.Sin(a) * r * 0.56f);
                    float a1 = a + 0.65f, a2 = a - 0.65f;
                    dl.AddLine(tip, new Vector2(tip.X + MathF.Cos(a1) * r * 0.28f, tip.Y + MathF.Sin(a1) * r * 0.28f), col, t * 0.95f);
                    dl.AddLine(tip, new Vector2(tip.X + MathF.Cos(a2) * r * 0.28f, tip.Y + MathF.Sin(a2) * r * 0.28f), col, t * 0.95f);
                }
                dl.AddCircleFilled(c, r * 0.16f, col, 8);
                break;

            case ModuleCategory.Turret:
                // Crisp weapon crosshair reticle + center dot
                dl.AddCircle(c, r * 0.66f, col, 20, t * 1.25f);
                dl.AddLine(new Vector2(c.X - r * 0.96f, c.Y), new Vector2(c.X - r * 0.36f, c.Y), col, t * 1.25f);
                dl.AddLine(new Vector2(c.X + r * 0.36f, c.Y), new Vector2(c.X + r * 0.96f, c.Y), col, t * 1.25f);
                dl.AddLine(new Vector2(c.X, c.Y - r * 0.96f), new Vector2(c.X, c.Y - r * 0.36f), col, t * 1.25f);
                dl.AddLine(new Vector2(c.X, c.Y + r * 0.36f), new Vector2(c.X, c.Y + r * 0.96f), col, t * 1.25f);
                dl.AddCircleFilled(c, r * 0.18f, col, 10);
                break;

            case ModuleCategory.Missile:
                // Bold angled rocket / missile with nosecone, fins, and exhaust
                dl.AddLine(new Vector2(c.X - r * 0.48f, c.Y + r * 0.48f), new Vector2(c.X + r * 0.44f, c.Y - r * 0.44f), col, t * 2.4f);
                dl.AddTriangleFilled(
                    new Vector2(c.X + r * 0.86f, c.Y - r * 0.86f),
                    new Vector2(c.X + r * 0.18f, c.Y - r * 0.56f),
                    new Vector2(c.X + r * 0.56f, c.Y - r * 0.18f), col);
                // Swept tail fins
                dl.AddTriangleFilled(
                    new Vector2(c.X - r * 0.25f, c.Y + r * 0.25f),
                    new Vector2(c.X - r * 0.82f, c.Y + r * 0.12f),
                    new Vector2(c.X - r * 0.52f, c.Y + r * 0.52f), col);
                dl.AddTriangleFilled(
                    new Vector2(c.X - r * 0.25f, c.Y + r * 0.25f),
                    new Vector2(c.X - r * 0.12f, c.Y + r * 0.82f),
                    new Vector2(c.X - r * 0.52f, c.Y + r * 0.52f), col);
                // Exhaust spark
                dl.AddLine(new Vector2(c.X - r * 0.62f, c.Y + r * 0.62f), new Vector2(c.X - r * 0.88f, c.Y + r * 0.88f), dim, t * 1.6f);
                break;

            case ModuleCategory.ShieldBooster:
                // Classic heraldic shield silhouette + bold '+' boost symbol
                dl.AddQuadFilled(
                    new Vector2(c.X - r * 0.72f, c.Y - r * 0.72f),
                    new Vector2(c.X + r * 0.72f, c.Y - r * 0.72f),
                    new Vector2(c.X + r * 0.66f, c.Y + r * 0.15f),
                    new Vector2(c.X - r * 0.66f, c.Y + r * 0.15f), dim);
                dl.AddTriangleFilled(
                    new Vector2(c.X - r * 0.66f, c.Y + r * 0.15f),
                    new Vector2(c.X + r * 0.66f, c.Y + r * 0.15f),
                    new Vector2(c.X, c.Y + r * 0.88f), dim);
                dl.AddLine(new Vector2(c.X - r * 0.72f, c.Y - r * 0.72f), new Vector2(c.X + r * 0.72f, c.Y - r * 0.72f), col, t * 1.25f);
                dl.AddLine(new Vector2(c.X + r * 0.72f, c.Y - r * 0.72f), new Vector2(c.X + r * 0.66f, c.Y + r * 0.15f), col, t * 1.25f);
                dl.AddLine(new Vector2(c.X + r * 0.66f, c.Y + r * 0.15f), new Vector2(c.X, c.Y + r * 0.88f), col, t * 1.25f);
                dl.AddLine(new Vector2(c.X, c.Y + r * 0.88f), new Vector2(c.X - r * 0.66f, c.Y + r * 0.15f), col, t * 1.25f);
                dl.AddLine(new Vector2(c.X - r * 0.66f, c.Y + r * 0.15f), new Vector2(c.X - r * 0.72f, c.Y - r * 0.72f), col, t * 1.25f);
                // '+' inside shield
                dl.AddLine(new Vector2(c.X, c.Y - r * 0.38f), new Vector2(c.X, c.Y + r * 0.34f), col, t * 1.5f);
                dl.AddLine(new Vector2(c.X - r * 0.36f, c.Y - r * 0.02f), new Vector2(c.X + r * 0.36f, c.Y - r * 0.02f), col, t * 1.5f);
                break;

            case ModuleCategory.ArmorRepairer:
                // Diagonal repair wrench (spanner)
                dl.AddLine(new Vector2(c.X - r * 0.62f, c.Y + r * 0.62f), new Vector2(c.X + r * 0.32f, c.Y - r * 0.32f), col, t * 1.9f);
                // Open C-jaw at top-right
                dl.AddCircle(new Vector2(c.X + r * 0.44f, c.Y - r * 0.44f), r * 0.34f, col, 14, t * 1.4f);
                dl.AddCircleFilled(new Vector2(c.X + r * 0.62f, c.Y - r * 0.62f), r * 0.18f, 0xFF0D0D11, 10);
                // Ring handle end at bottom-left
                dl.AddCircleFilled(new Vector2(c.X - r * 0.64f, c.Y + r * 0.64f), r * 0.20f, col, 10);
                break;

            case ModuleCategory.Afterburner:
                // Classic flame / thruster plume
                dl.AddTriangleFilled(
                    new Vector2(c.X, c.Y - r * 0.92f),
                    new Vector2(c.X - r * 0.62f, c.Y + r * 0.28f),
                    new Vector2(c.X + r * 0.62f, c.Y + r * 0.28f), col);
                dl.AddCircleFilled(new Vector2(c.X, c.Y + r * 0.28f), r * 0.56f, col, 16);
                // Inner bright/cutout flame core
                dl.AddTriangleFilled(
                    new Vector2(c.X, c.Y - r * 0.25f),
                    new Vector2(c.X - r * 0.28f, c.Y + r * 0.42f),
                    new Vector2(c.X + r * 0.28f, c.Y + r * 0.42f), 0xFF0D0D11);
                break;

            case ModuleCategory.Microwarpdrive:
                // High-speed double forward chevrons (>>) + speed lines
                dl.AddLine(new Vector2(c.X - r * 0.78f, c.Y - r * 0.56f), new Vector2(c.X - r * 0.12f, c.Y), col, t * 1.6f);
                dl.AddLine(new Vector2(c.X - r * 0.12f, c.Y), new Vector2(c.X - r * 0.78f, c.Y + r * 0.56f), col, t * 1.6f);
                dl.AddLine(new Vector2(c.X + r * 0.08f, c.Y - r * 0.56f), new Vector2(c.X + r * 0.76f, c.Y), col, t * 1.6f);
                dl.AddLine(new Vector2(c.X + r * 0.76f, c.Y), new Vector2(c.X + r * 0.08f, c.Y + r * 0.56f), col, t * 1.6f);
                dl.AddLine(new Vector2(c.X - r * 0.90f, c.Y), new Vector2(c.X - r * 0.36f, c.Y), dim, t * 1.1f);
                break;

            case ModuleCategory.CapBattery:
                // Battery silhouette with top terminal + lightning bolt
                dl.AddRectFilled(new Vector2(c.X - r * 0.26f, c.Y - r * 0.92f), new Vector2(c.X + r * 0.26f, c.Y - r * 0.70f), col, 1f);
                dl.AddRectFilled(new Vector2(c.X - r * 0.58f, c.Y - r * 0.70f), new Vector2(c.X + r * 0.58f, c.Y + r * 0.85f), dim, 2.5f);
                dl.AddRect(new Vector2(c.X - r * 0.58f, c.Y - r * 0.70f), new Vector2(c.X + r * 0.58f, c.Y + r * 0.85f), col, 2.5f, ImDrawFlags.None, t * 1.25f);
                // Lightning bolt inside battery
                dl.AddLine(new Vector2(c.X + r * 0.12f, c.Y - r * 0.44f), new Vector2(c.X - r * 0.22f, c.Y + r * 0.06f), col, t * 1.4f);
                dl.AddLine(new Vector2(c.X - r * 0.22f, c.Y + r * 0.06f), new Vector2(c.X + r * 0.22f, c.Y + r * 0.06f), col, t * 1.4f);
                dl.AddLine(new Vector2(c.X + r * 0.22f, c.Y + r * 0.06f), new Vector2(c.X - r * 0.12f, c.Y + r * 0.56f), col, t * 1.4f);
                break;

            case ModuleCategory.StashAnalyzer:
                // Magnifying glass (scan / analyze)
                dl.AddCircleFilled(new Vector2(c.X - r * 0.16f, c.Y - r * 0.16f), r * 0.52f, dim, 18);
                dl.AddCircle(new Vector2(c.X - r * 0.16f, c.Y - r * 0.16f), r * 0.52f, col, 18, t * 1.45f);
                dl.AddLine(new Vector2(c.X + r * 0.22f, c.Y + r * 0.22f), new Vector2(c.X + r * 0.82f, c.Y + r * 0.82f), col, t * 2.0f);
                dl.AddCircleFilled(new Vector2(c.X - r * 0.30f, c.Y - r * 0.30f), r * 0.12f, col, 8);
                break;

            case ModuleCategory.MiningUpgrade:
                // Hexagonal ore crystal + bold upward yield arrow
                dl.AddNgonFilled(new Vector2(c.X - r * 0.28f, c.Y + r * 0.24f), r * 0.46f, dim, 6);
                dl.AddNgon(new Vector2(c.X - r * 0.28f, c.Y + r * 0.24f), r * 0.46f, col, 6, t * 1.25f);
                dl.AddLine(new Vector2(c.X + r * 0.44f, c.Y + r * 0.48f), new Vector2(c.X + r * 0.44f, c.Y - r * 0.62f), col, t * 1.45f);
                dl.AddLine(new Vector2(c.X + r * 0.12f, c.Y - r * 0.28f), new Vector2(c.X + r * 0.44f, c.Y - r * 0.66f), col, t * 1.45f);
                dl.AddLine(new Vector2(c.X + r * 0.76f, c.Y - r * 0.28f), new Vector2(c.X + r * 0.44f, c.Y - r * 0.66f), col, t * 1.45f);
                break;

            case ModuleCategory.WeaponUpgrade:
                // Bullet / warhead + bold upward damage arrow
                dl.AddRectFilled(new Vector2(c.X - r * 0.62f, c.Y - r * 0.10f), new Vector2(c.X - r * 0.14f, c.Y + r * 0.70f), col, 1.5f);
                dl.AddTriangleFilled(
                    new Vector2(c.X - r * 0.38f, c.Y - r * 0.64f),
                    new Vector2(c.X - r * 0.62f, c.Y - r * 0.08f),
                    new Vector2(c.X - r * 0.14f, c.Y - r * 0.08f), col);
                dl.AddLine(new Vector2(c.X + r * 0.44f, c.Y + r * 0.56f), new Vector2(c.X + r * 0.44f, c.Y - r * 0.56f), col, t * 1.45f);
                dl.AddLine(new Vector2(c.X + r * 0.14f, c.Y - r * 0.22f), new Vector2(c.X + r * 0.44f, c.Y - r * 0.60f), col, t * 1.45f);
                dl.AddLine(new Vector2(c.X + r * 0.74f, c.Y - r * 0.22f), new Vector2(c.X + r * 0.44f, c.Y - r * 0.60f), col, t * 1.45f);
                break;

            case ModuleCategory.WarpStabilizer:
                // Anchor (warp stability / anti-scram)
                dl.AddCircle(new Vector2(c.X, c.Y - r * 0.62f), r * 0.22f, col, 12, t * 1.25f);
                dl.AddLine(new Vector2(c.X, c.Y - r * 0.40f), new Vector2(c.X, c.Y + r * 0.72f), col, t * 1.4f);
                dl.AddLine(new Vector2(c.X - r * 0.46f, c.Y - r * 0.16f), new Vector2(c.X + r * 0.46f, c.Y - r * 0.16f), col, t * 1.3f);
                dl.PathArcTo(new Vector2(c.X, c.Y + r * 0.12f), r * 0.66f, 0.25f, MathF.PI - 0.25f, 16);
                dl.PathStroke(col, ImDrawFlags.None, t * 1.45f);
                break;

            case ModuleCategory.BastionCore:
                // Fortress battlement / castle tower (siege mode)
                dl.AddRectFilled(new Vector2(c.X - r * 0.70f, c.Y - r * 0.18f), new Vector2(c.X + r * 0.70f, c.Y + r * 0.76f), dim, 1.5f);
                dl.AddRect(new Vector2(c.X - r * 0.70f, c.Y - r * 0.18f), new Vector2(c.X + r * 0.70f, c.Y + r * 0.76f), col, 1.5f, ImDrawFlags.None, t * 1.25f);
                // 3 battlements on top
                dl.AddRectFilled(new Vector2(c.X - r * 0.74f, c.Y - r * 0.68f), new Vector2(c.X - r * 0.34f, c.Y - r * 0.16f), col, 1f);
                dl.AddRectFilled(new Vector2(c.X - r * 0.20f, c.Y - r * 0.68f), new Vector2(c.X + r * 0.20f, c.Y - r * 0.16f), col, 1f);
                dl.AddRectFilled(new Vector2(c.X + r * 0.34f, c.Y - r * 0.68f), new Vector2(c.X + r * 0.74f, c.Y - r * 0.16f), col, 1f);
                // Center gate arch
                dl.AddRectFilled(new Vector2(c.X - r * 0.18f, c.Y + r * 0.22f), new Vector2(c.X + r * 0.18f, c.Y + r * 0.76f), col, 2f);
                break;

            case ModuleCategory.SectorClaimLink:
                // Flag on a mast (sector capture / claim)
                dl.AddLine(new Vector2(c.X - r * 0.46f, c.Y + r * 0.84f), new Vector2(c.X - r * 0.46f, c.Y - r * 0.82f), col, t * 1.45f);
                dl.AddTriangleFilled(
                    new Vector2(c.X - r * 0.42f, c.Y - r * 0.78f),
                    new Vector2(c.X + r * 0.78f, c.Y - r * 0.36f),
                    new Vector2(c.X - r * 0.42f, c.Y + r * 0.08f), col);
                dl.AddLine(new Vector2(c.X - r * 0.74f, c.Y + r * 0.84f), new Vector2(c.X - r * 0.18f, c.Y + r * 0.84f), col, t * 1.3f);
                break;

            case ModuleCategory.AutoLoot:
                // U-shaped horseshoe magnet (tractor auto-loot)
                dl.PathArcTo(new Vector2(c.X, c.Y + r * 0.08f), r * 0.56f, 0f, MathF.PI, 16);
                dl.PathStroke(col, ImDrawFlags.None, t * 1.9f);
                dl.AddLine(new Vector2(c.X - r * 0.56f, c.Y + r * 0.08f), new Vector2(c.X - r * 0.56f, c.Y - r * 0.56f), col, t * 1.9f);
                dl.AddLine(new Vector2(c.X + r * 0.56f, c.Y + r * 0.08f), new Vector2(c.X + r * 0.56f, c.Y - r * 0.56f), col, t * 1.9f);
                // Pole tips
                dl.AddRectFilled(new Vector2(c.X - r * 0.70f, c.Y - r * 0.72f), new Vector2(c.X - r * 0.42f, c.Y - r * 0.46f), col, 1f);
                dl.AddRectFilled(new Vector2(c.X + r * 0.42f, c.Y - r * 0.72f), new Vector2(c.X + r * 0.70f, c.Y - r * 0.46f), col, 1f);
                break;

            case ModuleCategory.RiftDrive:
                // Swirling dimensional vortex (3 spiral arms + glowing core)
                for (int i = 0; i < 3; i++)
                {
                    float a0 = i * (MathF.PI * 2f / 3f);
                    dl.PathArcTo(c, r * 0.74f, a0, a0 + 1.35f, 12);
                    dl.PathStroke(col, ImDrawFlags.None, t * 1.35f);
                    dl.PathArcTo(c, r * 0.44f, a0 + 0.6f, a0 + 1.85f, 10);
                    dl.PathStroke(dim, ImDrawFlags.None, t * 1.2f);
                }
                dl.AddCircleFilled(c, r * 0.24f, col, 12);
                break;

            case ModuleCategory.JumpPortalDrive:
                // Black hole / singularity with tilted accretion disk
                dl.AddEllipse(c, new Vector2(r * 0.96f, r * 0.34f), col, -0.35f, 20, t * 1.35f);
                dl.AddCircleFilled(c, r * 0.42f, 0xFF0A0A0E, 16);
                dl.AddCircle(c, r * 0.42f, col, 16, t * 1.35f);
                break;

            case ModuleCategory.TargetPainter:
                // Bullseye target + 4 corner lock-on brackets
                dl.AddCircle(c, r * 0.52f, col, 16, t * 1.2f);
                dl.AddCircleFilled(c, r * 0.20f, col, 10);
                float b = r * 0.84f, k = r * 0.42f;
                dl.AddLine(new Vector2(c.X - b, c.Y - k), new Vector2(c.X - b, c.Y - b), col, t * 1.25f);
                dl.AddLine(new Vector2(c.X - b, c.Y - b), new Vector2(c.X - k, c.Y - b), col, t * 1.25f);
                dl.AddLine(new Vector2(c.X + k, c.Y - b), new Vector2(c.X + b, c.Y - b), col, t * 1.25f);
                dl.AddLine(new Vector2(c.X + b, c.Y - b), new Vector2(c.X + b, c.Y - k), col, t * 1.25f);
                dl.AddLine(new Vector2(c.X - b, c.Y + k), new Vector2(c.X - b, c.Y + b), col, t * 1.25f);
                dl.AddLine(new Vector2(c.X - b, c.Y + b), new Vector2(c.X - k, c.Y + b), col, t * 1.25f);
                dl.AddLine(new Vector2(c.X + k, c.Y + b), new Vector2(c.X + b, c.Y + b), col, t * 1.25f);
                dl.AddLine(new Vector2(c.X + b, c.Y + b), new Vector2(c.X + b, c.Y + k), col, t * 1.25f);
                break;

            case ModuleCategory.SensorDisruptor:
                // Eye with diagonal slash (blind / disrupt sensors)
                dl.AddEllipse(c, new Vector2(r * 0.84f, r * 0.46f), col, 0f, 18, t * 1.25f);
                dl.AddCircleFilled(c, r * 0.24f, col, 12);
                dl.AddLine(new Vector2(c.X - r * 0.76f, c.Y + r * 0.72f), new Vector2(c.X + r * 0.76f, c.Y - r * 0.72f), col, t * 1.6f);
                break;

            case ModuleCategory.EcmJammer:
                // Signal waves with diagonal slash (ECM jammer)
                dl.AddCircleFilled(c, r * 0.18f, col, 10);
                dl.PathArcTo(c, r * 0.50f, -0.85f, 0.85f, 10);
                dl.PathStroke(col, ImDrawFlags.None, t * 1.2f);
                dl.PathArcTo(c, r * 0.82f, -0.85f, 0.85f, 12);
                dl.PathStroke(col, ImDrawFlags.None, t * 1.2f);
                dl.PathArcTo(c, r * 0.50f, MathF.PI - 0.85f, MathF.PI + 0.85f, 10);
                dl.PathStroke(col, ImDrawFlags.None, t * 1.2f);
                dl.PathArcTo(c, r * 0.82f, MathF.PI - 0.85f, MathF.PI + 0.85f, 12);
                dl.PathStroke(col, ImDrawFlags.None, t * 1.2f);
                dl.AddLine(new Vector2(c.X - r * 0.74f, c.Y + r * 0.74f), new Vector2(c.X + r * 0.74f, c.Y - r * 0.74f), col, t * 1.6f);
                break;

            case ModuleCategory.ShieldSiphon:
                // Lightning bolt siphoning into a shield arc
                dl.AddCircle(c, r * 0.74f, dim, 18, t * 1.3f);
                dl.AddLine(new Vector2(c.X + r * 0.22f, c.Y - r * 0.72f), new Vector2(c.X - r * 0.20f, c.Y + r * 0.02f), col, t * 1.6f);
                dl.AddLine(new Vector2(c.X - r * 0.20f, c.Y + r * 0.02f), new Vector2(c.X + r * 0.18f, c.Y + r * 0.02f), col, t * 1.6f);
                dl.AddLine(new Vector2(c.X + r * 0.18f, c.Y + r * 0.02f), new Vector2(c.X - r * 0.24f, c.Y + r * 0.74f), col, t * 1.6f);
                break;

            case ModuleCategory.EccmArray:
                // Shield with checkmark (EWAR countermeasure protection)
                dl.AddQuadFilled(
                    new Vector2(c.X - r * 0.70f, c.Y - r * 0.70f),
                    new Vector2(c.X + r * 0.70f, c.Y - r * 0.70f),
                    new Vector2(c.X + r * 0.64f, c.Y + r * 0.14f),
                    new Vector2(c.X - r * 0.64f, c.Y + r * 0.14f), dim);
                dl.AddTriangleFilled(
                    new Vector2(c.X - r * 0.64f, c.Y + r * 0.14f),
                    new Vector2(c.X + r * 0.64f, c.Y + r * 0.14f),
                    new Vector2(c.X, c.Y + r * 0.86f), dim);
                dl.AddLine(new Vector2(c.X - r * 0.70f, c.Y - r * 0.70f), new Vector2(c.X + r * 0.70f, c.Y - r * 0.70f), col, t * 1.2f);
                dl.AddLine(new Vector2(c.X + r * 0.70f, c.Y - r * 0.70f), new Vector2(c.X + r * 0.64f, c.Y + r * 0.14f), col, t * 1.2f);
                dl.AddLine(new Vector2(c.X + r * 0.64f, c.Y + r * 0.14f), new Vector2(c.X, c.Y + r * 0.86f), col, t * 1.2f);
                dl.AddLine(new Vector2(c.X, c.Y + r * 0.86f), new Vector2(c.X - r * 0.64f, c.Y + r * 0.14f), col, t * 1.2f);
                dl.AddLine(new Vector2(c.X - r * 0.64f, c.Y + r * 0.14f), new Vector2(c.X - r * 0.70f, c.Y - r * 0.70f), col, t * 1.2f);
                // Checkmark inside shield
                dl.AddLine(new Vector2(c.X - r * 0.34f, c.Y + r * 0.02f), new Vector2(c.X - r * 0.06f, c.Y + r * 0.32f), col, t * 1.5f);
                dl.AddLine(new Vector2(c.X - r * 0.06f, c.Y + r * 0.32f), new Vector2(c.X + r * 0.40f, c.Y - r * 0.28f), col, t * 1.5f);
                break;

            default:
                dl.AddCircleFilled(c, r * 0.55f, col, 12);
                break;
        }
    }

    private void DrawCombatLog(GameState s, int height, float scale)
    {
        float w = 445f * scale;
        float h = 204f * scale;
        ImGui.SetNextWindowPos(new Vector2(14f * scale, height - h - 14f * scale), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(w, h), ImGuiCond.Always);
        ImGui.SetNextWindowBgAlpha(0.78f);
        ImGui.Begin("##CombatLog", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoBringToFrontOnFocus);

        float inputRowH = 28f * scale;
        ImGui.BeginChild("##CombatLogScroll", new Vector2(0f, -(inputRowH + 4f * scale)), ImGuiChildFlags.None);
        foreach (var entry in s.Logs.Where(e => e.Message.StartsWith("[LOCAL]", StringComparison.Ordinal)).Take(18).Reverse().ToList())
        {
            var col = HexToVec4(entry.ColorHex);
            UiTextColoredWrapped(col, entry.Message);
        }
        if (ImGui.GetScrollY() >= ImGui.GetScrollMaxY() - 8f)
            ImGui.SetScrollHereY(1.0f);
        ImGui.EndChild();

        ImGui.Separator();
        float quickW = 94f * scale;
        float sendW = 58f * scale;
        ImGui.SetNextItemWidth(MathF.Max(80f * scale, ImGui.GetContentRegionAvail().X - sendW - quickW - 18f * scale));
        bool enterPressed = ImGui.InputTextWithHint("##LocalChatInput", "Type in Local Chat (ask for help, talk to pilots)...", ref _chatInput, 180, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine(0f, 6f * scale);
        if (ImGui.SmallButton("o7##chato7"))
            _engine.SendChatMessage("o7");
        ImGui.SameLine(0f, 4f * scale);
        if (ImGui.SmallButton("Help!##chathelp"))
            _engine.SendChatMessage("Help!");
        ImGui.SameLine(0f, 6f * scale);
        bool sendClicked = OrangeSmallButton("SEND##chat");
        if ((enterPressed || sendClicked) && !string.IsNullOrWhiteSpace(_chatInput))
        {
            _engine.SendChatMessage(_chatInput);
            _chatInput = "";
            if (enterPressed) ImGui.SetKeyboardFocusHere(-1);
        }
        ImGui.End();
    }

    private static void DrawToast(string msg, int width, int height, float scale)
    {
        if (width <= 0 || height <= 0) return;
        var dl = ImGui.GetForegroundDrawList();
        var textSize = ImGui.CalcTextSize(msg);
        float padX = 20f * scale;
        float padY = 10f * scale;
        float boxW = textSize.X + padX * 2f;
        float boxH = textSize.Y + padY * 2f;
        float minX = boxW * 0.5f + 12f;
        float maxX = width - minX;
        float cx = minX <= maxX ? Math.Clamp(width * 0.5f, minX, maxX) : width * 0.5f;
        float minY = boxH * 0.5f + 12f;
        float maxY = height - minY;
        float cy = minY <= maxY ? Math.Clamp(height - 115f * scale, minY, maxY) : height * 0.5f;
        var pMin = new Vector2(cx - boxW * 0.5f, cy - boxH * 0.5f);
        var pMax = new Vector2(cx + boxW * 0.5f, cy + boxH * 0.5f);
        float radius = 8f * scale;

        dl.AddRectFilled(pMin + new Vector2(2f, 3f), pMax + new Vector2(2f, 3f), 0x88000000, radius);
        dl.AddRectFilled(pMin, pMax, 0xF40B131D, radius);
        dl.AddRect(pMin, pMax, 0xFFD47800, radius, ImDrawFlags.None, 1.8f * scale);
        dl.AddText(new Vector2(pMin.X + padX, pMin.Y + padY), 0xFF3FADFA, msg);
    }

    // ===================== FULL OVERLAYS =====================

    private void DrawStationOverlay(GameState s, int width, int height, float scale)
    {
        BeginCenteredModal($"STARPORT COMMAND DECK — {s.CurrentSystem.StationName}", width, height, 0.90f, 0.88f);
        bool isHome = s.HomeCitadelSystemId == s.CurrentSystemId;
        bool isInsured = _engine.IsShipInsured(s.ActiveShipId);
        long insCost = _engine.GetInsuranceCost(s.ActiveShipId);
        int doneJobs = s.ManufacturingJobs.Count(j => j.Completed);
        int readyContracts = s.Contracts.Count(c => c.Completed);

        // ── ARCADE COMMAND HEADER BANNER ──
        var dl = ImGui.GetWindowDrawList();
        var hdrMin = ImGui.GetCursorScreenPos();
        float availW = ImGui.GetContentRegionAvail().X;
        float hdrH = 66f * scale;
        var hdrMax = new Vector2(hdrMin.X + availW, hdrMin.Y + hdrH);

        dl.AddRectFilledMultiColor(
            hdrMin, hdrMax,
            ImGui.ColorConvertFloat4ToU32(new Vector4(0.08f, 0.10f, 0.15f, 0.96f)),
            ImGui.ColorConvertFloat4ToU32(new Vector4(0.14f, 0.09f, 0.07f, 0.96f)),
            ImGui.ColorConvertFloat4ToU32(new Vector4(0.09f, 0.07f, 0.08f, 0.96f)),
            ImGui.ColorConvertFloat4ToU32(new Vector4(0.06f, 0.08f, 0.12f, 0.96f)));
        dl.AddRect(hdrMin, hdrMax, ImGui.ColorConvertFloat4ToU32(new Vector4(0.000f, 0.471f, 0.831f, 0.55f)), 8f * scale, ImDrawFlags.None, 1.4f * scale);
        DrawArcadeCornerTicks(dl, hdrMin, hdrMax, ImGui.ColorConvertFloat4ToU32(new Vector4(0.98f, 0.68f, 0.25f, 0.95f)), 10f * scale, 2f * scale);

        ImGui.SetCursorScreenPos(new Vector2(hdrMin.X + 12f * scale, hdrMin.Y + 8f * scale));
        ImGui.BeginGroup();
        UiTextColored(new Vector4(0.169f, 0.584f, 0.910f, 1f), $"{(s.CurrentSystem.StationName ?? "STARPORT").ToUpperInvariant()}");
        ImGui.SameLine();
        UiTextDisabled("  //  ");
        ImGui.SameLine();
        UiTextColored(new Vector4(0.22f, 0.74f, 0.97f, 1f), $"{s.ActiveShip.Name.ToUpperInvariant()} [{s.ActiveShip.ClassLabel}]");
        ImGui.SameLine();
        UiTextDisabled("  //  ");
        ImGui.SameLine();
        UiTextColored(new Vector4(0.20f, 0.92f, 0.50f, 1f), $"CR {GameEngine.FormatCr(s.Credits)}");
        ImGui.SameLine();
        UiTextDisabled($"  (Market {s.CurrentSystem.MarketPriceMultiplier:0.00}x)");

        // Second header row: Home Hub, Auto-Insure, Insurance status
        if (isHome)
            UiTextColored(new Vector4(0.20f, 0.90f, 0.48f, 1f), "★ HOME HUB ACTIVE");
        else
        {
            string homeSys = GalaxyMap.SystemById.TryGetValue(s.HomeCitadelSystemId, out var hs) ? hs.Name : s.HomeCitadelSystemId;
            UiTextDisabled($"Home Hub: {homeSys}");
            ImGui.SameLine();
            if (ImGui.SmallButton("SET HOME##sethome")) { _engine.SetHomeCitadel(); }
        }
        ImGui.SameLine();
        UiTextDisabled("  |  ");
        ImGui.SameLine();
        bool autoIns = s.AutoInsureShips;
        if (ImGui.Checkbox("AUTO-INSURE (18%)##autoins", ref autoIns))
            _engine.ToggleAutoInsureShips();
        ImGui.SameLine();
        UiTextDisabled("  |  ");
        ImGui.SameLine();
        if (isInsured)
        {
            UiTextColored(new Vector4(0.20f, 0.88f, 0.48f, 1f),
                s.ActiveShipId == "corvette_drifter" ? "STATION SHIP (No Insurance Needed)" : "HULL INSURED");
        }
        else
        {
            UiTextColored(new Vector4(0.96f, 0.32f, 0.32f, 1f), "UNINSURED!");
            ImGui.SameLine();
            if (OrangeSmallButton($"INSURE ({GameEngine.FormatCr(insCost)})##insship"))
                _engine.BuyShipInsurance();
        }
        int uninsuredCount = s.OwnedShipIds.Count(id => id != "corvette_drifter" && !s.InsuredShipIds.Contains(id));
        if (uninsuredCount > 0)
        {
            ImGui.SameLine();
            if (OrangeSmallButton($"INSURE ALL ({uninsuredCount})##insall"))
                _engine.InsureAllShips();
        }
        int regStanding = s.GetRegionStanding();
        ImGui.SameLine();
        UiTextDisabled("  |  ");
        ImGui.SameLine();
        UiTextColored(regStanding >= 1 ? new Vector4(0.20f, 0.88f, 0.48f, 1f) : regStanding == 0 ? new Vector4(0.98f, 0.78f, 0.20f, 1f) : new Vector4(0.96f, 0.32f, 0.32f, 1f),
            $"POLICE STANDING: {regStanding:+0;-0;0}");
        if (regStanding < 0)
        {
            long bCost = s.GetRegionalBountyCost();
            ImGui.SameLine();
            if (OrangeSmallButton($"PAY BOUNTY ({GameEngine.FormatCr(bCost)})##paybounty"))
                _engine.PayRegionalBounty();
        }
        ImGui.EndGroup();

        // Right-aligned UNDOCK & HIDE UI buttons
        float btnW = 112f * scale;
        float hideW = 86f * scale;
        ImGui.SetCursorScreenPos(new Vector2(hdrMax.X - btnW - hideW - 22f * scale, hdrMin.Y + 14f * scale));
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.000f, 0.471f, 0.831f, 1f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(1.00f, 0.62f, 0.20f, 1f));
        ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.05f, 0.05f, 0.07f, 1f));
        if (ImGui.Button("UNDOCK", new Vector2(btnW, 38f * scale))) { _engine.Undock(); }
        ImGui.PopStyleColor(3);
        ImGui.SameLine();
        if (ImGui.Button("HIDE UI", new Vector2(hideW, 38f * scale))) { _engine.SetOverlay(ActiveOverlay.None); }

        ImGui.SetCursorScreenPos(new Vector2(hdrMin.X, hdrMax.Y + 8f * scale));
        ImGui.Dummy(Vector2.Zero);

        // ── STYLIZED ARCADE ICON NAVIGATION BAR ──
        DrawArcadeStationTabs(s, availW, scale, doneJobs, readyContracts);
        ImGui.Spacing();

        // ── TAB CONTENT ──
        switch (_stationTab)
        {
            case 0:
                DrawShipLayoutTab(s, scale);
                break;
            case 1:
                DrawHangarAndMarketTab(s, scale);
                break;
            case 2:
                DrawArcadeShipyardTab(s, scale);
                break;
            case 3:
                DrawArcadeIndustryTab(s, scale);
                break;
            case 4:
                DrawArcadeContractsTab(s, scale);
                break;
            default:
                DrawDockTradeTab(s, scale);
                break;
        }

        // Render drag ghost on foreground if actively dragging a module
        if (_layoutDragSource != LayoutDragSource.None)
        {
            DrawLayoutDragGhost(scale);
            if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
            {
                _layoutDragSource = LayoutDragSource.None;
                _layoutDragModuleId = null;
                _layoutDragFromSlotIndex = -1;
                _layoutDragDropHandled = false;
            }
        }

        ImGui.End();
    }

    private static void DrawArcadeCornerTicks(ImDrawListPtr dl, Vector2 min, Vector2 max, uint col, float len, float thick)
    {
        dl.AddLine(min, new Vector2(min.X + len, min.Y), col, thick);
        dl.AddLine(min, new Vector2(min.X, min.Y + len), col, thick);
        dl.AddLine(new Vector2(max.X, min.Y), new Vector2(max.X - len, min.Y), col, thick);
        dl.AddLine(new Vector2(max.X, min.Y), new Vector2(max.X, min.Y + len), col, thick);
        dl.AddLine(new Vector2(min.X, max.Y), new Vector2(min.X + len, max.Y), col, thick);
        dl.AddLine(new Vector2(min.X, max.Y), new Vector2(min.X, max.Y - len), col, thick);
        dl.AddLine(max, new Vector2(max.X - len, max.Y), col, thick);
        dl.AddLine(max, new Vector2(max.X, max.Y - len), col, thick);
    }

    private void DrawArcadeStationTabs(GameState s, float availW, float scale, int doneJobs, int readyContracts)
    {
        var tabs = new (int Id, string Label, string Badge, Vector4 Accent)[]
        {
            (0, "SHIP LAYOUT", $"{s.Modules.Count}/{s.ActiveShip.HighSlots + s.ActiveShip.MidSlots + s.ActiveShip.LowSlots}", new Vector4(0.000f, 0.471f, 0.831f, 1f)),
            (1, "HANGAR & MARKET", "", new Vector4(0.22f, 0.74f, 0.97f, 1f)),
            (2, "SHIPYARD", $"{s.OwnedShipIds.Count}/{GameCatalog.Ships.Count}", new Vector4(0.169f, 0.584f, 0.910f, 1f)),
            (3, "INDUSTRY", doneJobs > 0 ? $"{doneJobs} READY" : "", new Vector4(0.20f, 0.88f, 0.48f, 1f)),
            (4, "CONTRACTS", readyContracts > 0 ? $"{readyContracts} CLAIM" : "", new Vector4(0.76f, 0.52f, 1.0f, 1f)),
            (5, "TRADE", s.LeasedShips.Count > 0 || s.HiredForemen.Count > 0 ? $"{s.LeasedShips.Count}L/{s.HiredForemen.Count}F" : "BARTER", new Vector4(0.98f, 0.78f, 0.20f, 1f)),
        };

        float gap = 8f * scale;
        float tabW = (availW - gap * (tabs.Length - 1)) / tabs.Length;
        float tabH = 44f * scale;
        var dl = ImGui.GetWindowDrawList();
        var startPos = ImGui.GetCursorScreenPos();

        for (int i = 0; i < tabs.Length; i++)
        {
            var t = tabs[i];
            var pMin = new Vector2(startPos.X + i * (tabW + gap), startPos.Y);
            var pMax = new Vector2(pMin.X + tabW, pMin.Y + tabH);
            bool active = _stationTab == t.Id;

            ImGui.SetCursorScreenPos(pMin);
            if (ImGui.InvisibleButton($"##ArcadeTab_{t.Id}", new Vector2(tabW, tabH)))
                _stationTab = t.Id;
            bool hovered = ImGui.IsItemHovered();

            uint bgCol = active
                ? ImGui.ColorConvertFloat4ToU32(new Vector4(t.Accent.X * 0.22f, t.Accent.Y * 0.22f, t.Accent.Z * 0.22f, 0.95f))
                : hovered
                    ? ImGui.ColorConvertFloat4ToU32(new Vector4(0.15f, 0.16f, 0.20f, 0.92f))
                    : ImGui.ColorConvertFloat4ToU32(new Vector4(0.09f, 0.10f, 0.13f, 0.90f));
            uint borderCol = active
                ? ImGui.ColorConvertFloat4ToU32(t.Accent)
                : hovered
                    ? ImGui.ColorConvertFloat4ToU32(new Vector4(0.45f, 0.48f, 0.56f, 0.85f))
                    : ImGui.ColorConvertFloat4ToU32(new Vector4(0.20f, 0.22f, 0.28f, 0.85f));

            dl.AddRectFilled(pMin, pMax, bgCol, 7f * scale);
            dl.AddRect(pMin, pMax, borderCol, 7f * scale, ImDrawFlags.None, (active ? 1.8f : 1.0f) * scale);
            if (active)
            {
                dl.AddRectFilled(
                    new Vector2(pMin.X + 10f * scale, pMax.Y - 3f * scale),
                    new Vector2(pMax.X - 10f * scale, pMax.Y),
                    ImGui.ColorConvertFloat4ToU32(t.Accent), 2f * scale);
            }

            // Tab vector icon
            var iconC = new Vector2(pMin.X + 22f * scale, pMin.Y + tabH * 0.5f);
            uint icCol = ImGui.ColorConvertFloat4ToU32(active ? t.Accent : new Vector4(0.68f, 0.72f, 0.78f, 1f));
            DrawStationTabIcon(dl, iconC, 9.5f * scale, t.Id, icCol, scale);

            // Tab label
            uint txtCol = ImGui.ColorConvertFloat4ToU32(active ? new Vector4(0.98f, 0.98f, 1f, 1f) : new Vector4(0.75f, 0.78f, 0.84f, 1f));
            dl.AddText(new Vector2(pMin.X + 38f * scale, pMin.Y + (string.IsNullOrEmpty(t.Badge) ? 14f : 8f) * scale), txtCol, t.Label);

            if (!string.IsNullOrEmpty(t.Badge))
            {
                dl.AddText(new Vector2(pMin.X + 38f * scale, pMin.Y + 24f * scale),
                    ImGui.ColorConvertFloat4ToU32(t.Accent), t.Badge);
            }
        }

        ImGui.SetCursorScreenPos(new Vector2(startPos.X, startPos.Y + tabH + 6f * scale));
        ImGui.Dummy(Vector2.Zero);
    }

    private static void DrawStationTabIcon(ImDrawListPtr dl, Vector2 c, float r, int tabId, uint col, float scale)
    {
        float th = MathF.Max(1.4f, 1.6f * scale);
        switch (tabId)
        {
            case 0: // Ship Layout (ship chevron + hardpoint dots)
                dl.AddTriangle(
                    new Vector2(c.X, c.Y - r),
                    new Vector2(c.X + r * 0.85f, c.Y + r * 0.75f),
                    new Vector2(c.X - r * 0.85f, c.Y + r * 0.75f), col, th);
                dl.AddCircleFilled(new Vector2(c.X, c.Y + r * 0.1f), r * 0.22f, col, 8);
                break;
            case 1: // Hangar & Market (hexagonal ore crate)
                dl.AddNgon(c, r * 0.92f, col, 6, th);
                dl.AddLine(new Vector2(c.X - r * 0.55f, c.Y), new Vector2(c.X + r * 0.55f, c.Y), col, th);
                dl.AddLine(new Vector2(c.X, c.Y - r * 0.55f), new Vector2(c.X, c.Y + r * 0.55f), col, th);
                break;
            case 2: // Shipyard (swept wing hull)
                dl.AddQuad(
                    new Vector2(c.X, c.Y - r),
                    new Vector2(c.X + r, c.Y + r * 0.4f),
                    new Vector2(c.X, c.Y + r * 0.9f),
                    new Vector2(c.X - r, c.Y + r * 0.4f), col, th);
                break;
            case 3: // Industry (gear ring)
                dl.AddCircle(c, r * 0.72f, col, 12, th);
                dl.AddCircleFilled(c, r * 0.28f, col, 8);
                break;
            case 4: // Contracts (diamond mission badge)
                dl.AddQuad(
                    new Vector2(c.X, c.Y - r),
                    new Vector2(c.X + r * 0.8f, c.Y),
                    new Vector2(c.X, c.Y + r),
                    new Vector2(c.X - r * 0.8f, c.Y), col, th);
                break;
            default: // Trade (dual swap arrows)
                dl.AddLine(new Vector2(c.X - r * 0.8f, c.Y - r * 0.35f), new Vector2(c.X + r * 0.8f, c.Y - r * 0.35f), col, th);
                dl.AddLine(new Vector2(c.X + r * 0.45f, c.Y - r * 0.75f), new Vector2(c.X + r * 0.8f, c.Y - r * 0.35f), col, th);
                dl.AddLine(new Vector2(c.X + r * 0.8f, c.Y + r * 0.35f), new Vector2(c.X - r * 0.8f, c.Y + r * 0.35f), col, th);
                dl.AddLine(new Vector2(c.X - r * 0.45f, c.Y + r * 0.75f), new Vector2(c.X - r * 0.8f, c.Y + r * 0.35f), col, th);
                break;
        }
    }

    private void DrawDockTradeTab(GameState s, float scale)
    {
        _engine.EnsureDockTradeOffers(false, _tradeFilterShipId);

        // Sub-tab selector: BLACKMARKET MODULES | SHIP LEASING | MINING FOREMEN
        string[] subLabels =
        {
            "BLACKMARKET MODULES",
            $"SHIP LEASING ({s.LeasedShips.Count})",
            $"MINING FOREMEN ({s.HiredForemen.Count})"
        };
        for (int i = 0; i < subLabels.Length; i++)
        {
            if (i > 0) ImGui.SameLine();
            bool sel = _tradeSubTab == i;
            if (sel)
            {
                ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.000f, 0.471f, 0.831f, 1f));
                ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.05f, 0.05f, 0.07f, 1f));
            }
            if (ImGui.Button($"{subLabels[i]}##trsub_{i}"))
                _tradeSubTab = i;
            if (sel) ImGui.PopStyleColor(2);
        }

        ImGui.Separator();
        ImGui.Spacing();

        if (_tradeSubTab == 0)
            DrawNpcTradeAndBarterSubTab(s, scale);
        else if (_tradeSubTab == 1)
            DrawShipLeasingSubTab(s, scale);
        else
            DrawMiningForemenSubTab(s, scale);
    }

    private void DrawNpcTradeAndBarterSubTab(GameState s, float scale)
    {
        string activeFilterId = string.IsNullOrEmpty(_tradeFilterShipId) ? s.ActiveShipId : _tradeFilterShipId;
        var filterShip = GameCatalog.ShipById.GetValueOrDefault(activeFilterId) ?? s.ActiveShip;

        UiTextColored(new Vector4(0.78f, 0.52f, 0.98f, 1f), "BLACKMARKET MODULES — DISCOUNTED NPC SHIP GEAR (KNOCKOFF / NORMAL / MODDED)");

        // Ship Filter Bar: Current Ship quick button + Full Ship Catalog Dropdown + Refresh
        bool isCurrentShip = string.IsNullOrEmpty(_tradeFilterShipId) || _tradeFilterShipId == s.ActiveShipId;
        if (isCurrentShip)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.000f, 0.471f, 0.831f, 1f));
            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.05f, 0.05f, 0.07f, 1f));
        }
        if (ImGui.SmallButton($"CURRENT SHIP ({s.ActiveShip.Name})##bm_cur"))
        {
            _tradeFilterShipId = null;
            _engine.EnsureDockTradeOffers(true, null);
        }
        if (isCurrentShip) ImGui.PopStyleColor(2);

        ImGui.SameLine();
        ImGui.SetNextItemWidth(260f * scale);
        string comboPreview = $"{filterShip.Name} [{filterShip.ClassLabel}]";
        if (ImGui.BeginCombo("##BmShipFilter", comboPreview))
        {
            foreach (var sh in GameCatalog.Ships)
            {
                bool owned = s.OwnedShipIds.Contains(sh.Id);
                bool active = sh.Id == s.ActiveShipId;
                string badge = active ? " ★ ACTIVE" : owned ? " [OWNED]" : "";
                bool sel = sh.Id == activeFilterId;
                if (ImGui.Selectable($"{sh.Name} ({sh.ClassLabel}){badge}##bms_{sh.Id}", sel))
                {
                    _tradeFilterShipId = sh.Id == s.ActiveShipId ? null : sh.Id;
                    _engine.EnsureDockTradeOffers(true, _tradeFilterShipId);
                }
            }
            ImGui.EndCombo();
        }

        ImGui.SameLine();
        if (ImGui.SmallButton("REFRESH STOCK##trref"))
            _engine.EnsureDockTradeOffers(true, _tradeFilterShipId);

        ImGui.Spacing();

        float panelH = MathF.Max(260f * scale, ImGui.GetContentRegionAvail().Y - 6f * scale);
        ImGui.BeginChild("##BlackMarketList", new Vector2(0, panelH), ImGuiChildFlags.Borders);

        var grouped = s.DockTradeOffers
            .Where(o => !o.IsShip)
            .GroupBy(o => string.IsNullOrEmpty(o.BaseModuleId) ? GameCatalog.GetBaseModuleId(o.ItemId) : o.BaseModuleId)
            .ToList();

        if (grouped.Count == 0)
        {
            UiTextDisabled("No blackmarket modules available for this hull. Click REFRESH STOCK.");
        }
        else
        {
            foreach (var grp in grouped)
            {
                var baseMod = GameCatalog.ModuleById.GetValueOrDefault(grp.Key);
                if (baseMod != null)
                {
                    Vector4 slotCol = SlotAccentColor(baseMod.Slot);
                    string slotBadge = baseMod.Slot switch
                    {
                        ModuleSlotType.High => "[HIGH SLOT]",
                        ModuleSlotType.Mid => "[MID SLOT]",
                        _ => "[LOW SLOT]"
                    };
                    UiTextColored(slotCol, slotBadge);
                    ImGui.SameLine();
                    UiTextColored(new Vector4(0.95f, 0.95f, 0.96f, 1f), baseMod.Name);
                    ImGui.SameLine();
                    UiTextDisabled($"  •  {baseMod.Category}  •  Store: {GameEngine.FormatCr(baseMod.Price)}");
                    if (!string.IsNullOrEmpty(baseMod.Description))
                        UiTextDisabled(baseMod.Description);
                }
                else
                {
                    UiTextColored(new Vector4(0.95f, 0.95f, 0.96f, 1f), grp.Key);
                }

                if (ImGui.BeginTable($"##BmRow_{grp.Key}", 3, ImGuiTableFlags.SizingStretchSame))
                {
                    ImGui.TableNextRow();
                    var ordered = grp.OrderBy(o => (int)o.Tier).ToList();
                    for (int t = 0; t < ordered.Count && t < 3; t++)
                    {
                        var offer = ordered[t];
                        var offerMod = GameCatalog.ModuleById.GetValueOrDefault(offer.ItemId) ?? baseMod;
                        ImGui.TableSetColumnIndex(t);

                        Vector4 tierCol = offer.Tier switch
                        {
                            BlackMarketTier.Knockoff => new Vector4(0.96f, 0.62f, 0.14f, 1f),
                            BlackMarketTier.Blackmarket => new Vector4(0.76f, 0.52f, 0.99f, 1f),
                            _ => new Vector4(0.22f, 0.74f, 0.97f, 1f)
                        };
                        string tierLabel = offer.Tier switch
                        {
                            BlackMarketTier.Knockoff => "CHEAP KNOCKOFF",
                            BlackMarketTier.Blackmarket => "BLACKMARKET MOD",
                            _ => "NORMAL (SURPLUS)"
                        };

                        ImGui.PushStyleColor(ImGuiCol.ChildBg, new Vector4(0.10f, 0.11f, 0.14f, 0.94f));
                        ImGui.BeginChild($"##BmCard_{offer.Id}", new Vector2(0, 0), ImGuiChildFlags.Borders | ImGuiChildFlags.AutoResizeY, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);

                        UiTextColored(tierCol, tierLabel);
                        ImGui.SameLine();
                        UiTextColored(new Vector4(0.20f, 0.92f, 0.50f, 1f), $"-{offer.DiscountPct}%");

                        if (offerMod != null)
                        {
                            Vector4 cardSlotCol = SlotAccentColor(offerMod.Slot);
                            string cardSlotBadge = offerMod.Slot switch
                            {
                                ModuleSlotType.High => "[HIGH SLOT]",
                                ModuleSlotType.Mid => "[MID SLOT]",
                                _ => "[LOW SLOT]"
                            };
                            UiTextColored(cardSlotCol, cardSlotBadge);
                            ImGui.SameLine();
                            UiTextColored(new Vector4(0.95f, 0.95f, 0.96f, 1f), baseMod?.Name ?? offerMod.Name);

                            var statParts = new List<string> { FormatModuleShortStat(offerMod) };
                            if (offerMod.CycleSeconds > 0f) statParts.Add($"{offerMod.CycleSeconds:0.0}s cycle");
                            else statParts.Add("Passive");
                            if (offerMod.RangeKm > 0f) statParts.Add($"{offerMod.RangeKm:0.#} km");
                            if (offerMod.CapCost > 0f) statParts.Add($"{offerMod.CapCost:0} CAP");
                            UiTextColored(new Vector4(0.86f, 0.90f, 0.96f, 1f), string.Join("  |  ", statParts));
                        }

                        UiTextDisabled(string.IsNullOrEmpty(offer.OriginTag) ? offer.TraderRole : offer.OriginTag);
                        UiTextDisabled($"Seller: {offer.TraderName}");

                        if (offer.Sold)
                        {
                            UiTextDisabled("PURCHASED (IN VAULT)");
                        }
                        else
                        {
                            bool canAfford = s.Credits >= offer.FinalPrice;
                            UiTextColored(canAfford ? new Vector4(0.20f, 0.92f, 0.50f, 1f) : new Vector4(0.96f, 0.35f, 0.35f, 1f),
                                GameEngine.FormatCr(offer.FinalPrice));
                            ImGui.SameLine();
                            if (OrangeSmallButton($"BUY##buy_{offer.Id}"))
                                _engine.BuyOrTradeNpcOffer(offer.Id, null, null);
                        }

                        ImGui.EndChild();
                        ImGui.PopStyleColor();
                    }
                    ImGui.EndTable();
                }
                ImGui.Spacing();
            }
        }

        ImGui.EndChild();
    }

    private void DrawShipLeasingSubTab(GameState s, float scale)
    {
        long totalAccrued = s.LeasedShips.Values.Sum(l => l.AccruedCr);
        UiTextColored(new Vector4(0.22f, 0.74f, 0.97f, 1f), "SHIP LEASING — RENT OUT IDLE SHIPS FOR PASSIVE CREDITS");
        if (totalAccrued > 0)
        {
            ImGui.SameLine();
            if (OrangeSmallButton($"COLLECT ALL (+{GameEngine.FormatCr(totalAccrued)} CR)##colleases"))
                _engine.CollectAllLeasePayouts();
        }
        ImGui.Spacing();

        // Active Leases
        if (s.LeasedShips.Count > 0)
        {
            UiTextColored(new Vector4(0.20f, 0.92f, 0.50f, 1f), "ACTIVE LEASES");
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            foreach (var kv in s.LeasedShips.ToList())
            {
                var lease = kv.Value;
                string shipName = GameCatalog.ShipById.TryGetValue(lease.ShipId, out var sh) ? sh.Name : lease.ShipId;
                long remSec = Math.Max(0L, (lease.EndsAtMs - now) / 1000L);
                ImGui.BulletText($"{shipName} -> {lease.LesseeName} | {GameEngine.FormatCr(lease.RatePerHourCr)} CR/hr | Accrued: {GameEngine.FormatCr(lease.AccruedCr)} CR | {remSec / 60}m {remSec % 60}s left");
                ImGui.SameLine();
                if (ImGui.SmallButton($"RECALL##rec_{lease.ShipId}"))
                    _engine.RecallLeasedShip(lease.ShipId);
            }
            ImGui.Separator();
            ImGui.Spacing();
        }

        // Idle Ships Available to Lease
        UiTextColored(new Vector4(0.169f, 0.584f, 0.910f, 1f), "AVAILABLE SHIPS IN HANGAR");
        var leaseable = s.OwnedShipIds.Where(id => id != s.ActiveShipId && id != "corvette_drifter" && !s.LeasedShips.ContainsKey(id)).ToList();
        if (leaseable.Count == 0)
        {
            UiTextDisabled("No idle ships available to lease. Your active ship and the free station Drifter Mk I cannot be leased — buy or board another ship first.");
        }
        else
        {
            foreach (var sid in leaseable)
            {
                if (!GameCatalog.ShipById.TryGetValue(sid, out var sh)) continue;
                long pay10 = _engine.GetShipLeasePayout(s, sid, 10);
                long pay30 = _engine.GetShipLeasePayout(s, sid, 30);
                long pay60 = _engine.GetShipLeasePayout(s, sid, 60);
                ImGui.TextUnformatted($"{sh.Name} [{sh.ClassLabel}]");
                ImGui.SameLine();
                if (ImGui.SmallButton($"10m ({GameEngine.FormatCr(pay10)})##l10_{sid}")) _engine.LeaseShip(sid, 10);
                ImGui.SameLine();
                if (ImGui.SmallButton($"30m ({GameEngine.FormatCr(pay30)})##l30_{sid}")) _engine.LeaseShip(sid, 30);
                ImGui.SameLine();
                if (OrangeSmallButton($"60m ({GameEngine.FormatCr(pay60)})##l60_{sid}")) _engine.LeaseShip(sid, 60);
            }
        }
    }

    private void DrawMiningForemenSubTab(GameState s, float scale)
    {
        UiTextColored(new Vector4(0.169f, 0.584f, 0.910f, 1f), "MINING FOREMEN — HIRE AUTONOMOUS CREWS TO MINE FOR YOU");
        UiTextDisabled("Always available to view, but hiring a full mining crew is expensive. Ore is deposited directly into your Station Hangar.");
        ImGui.Spacing();

        float panelH = MathF.Max(220f * scale, ImGui.GetContentRegionAvail().Y - 6f * scale);
        ImGui.BeginChild("##MiningForemenList", new Vector2(0, panelH), ImGuiChildFlags.None);

        // Active Hired Foremen
        if (s.HiredForemen.Count > 0)
        {
            UiTextColored(new Vector4(0.20f, 0.92f, 0.50f, 1f), $"HIRED FOREMAN CREWS ({s.HiredForemen.Count})");
            foreach (var crew in s.HiredForemen.ToList())
            {
                string oreName = ResourceCatalog.Ore(crew.TargetOre).DisplayName;
                string status = crew.Active ? "MINING" : "PAUSED";
                ImGui.TextUnformatted($"[{status}] {crew.ForemanName} — {crew.CrewTitle} | {crew.UnitsPerMinute} u/min {oreName} | Upkeep: {GameEngine.FormatCr(crew.UpkeepPerMinuteCr)}/min | Mined: {crew.TotalUnitsMined:N0} u");
                ImGui.SameLine();
                if (ImGui.SmallButton(crew.Active ? $"PAUSE##fp_{crew.Id}" : $"RESUME##fr_{crew.Id}"))
                    _engine.ToggleForemanCrew(crew.Id);
                ImGui.SameLine();
                if (ImGui.SmallButton($"DISMISS##fd_{crew.Id}"))
                    _engine.DismissForemanCrew(crew.Id);
            }
            ImGui.Separator();
            ImGui.Spacing();
        }

        // Available Foreman Tiers to Hire
        UiTextColored(new Vector4(0.22f, 0.74f, 0.97f, 1f), "HIRE A FOREMAN CREW");
        foreach (var tier in ForemanCatalog.Tiers)
        {
            long hireCost = (long)(tier.HireCostCr * s.ReplacementCostMultiplier);
            bool canAfford = s.Credits >= hireCost;

            ImGui.BeginChild($"##ForemanTier_{tier.Id}", new Vector2(0, 0), ImGuiChildFlags.Borders | ImGuiChildFlags.AutoResizeY, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
            UiTextColored(new Vector4(0.169f, 0.584f, 0.910f, 1f), tier.Title);
            ImGui.SameLine();
            UiTextColored(canAfford ? new Vector4(0.20f, 0.92f, 0.50f, 1f) : new Vector4(0.96f, 0.32f, 0.32f, 1f),
                $"  |  Hire: {GameEngine.FormatCr(hireCost)}");
            ImGui.SameLine();
            UiTextDisabled($"  |  Upkeep: {GameEngine.FormatCr(tier.UpkeepPerMinuteCr)}/min  |  Yield: {tier.UnitsPerMinute} {ResourceCatalog.Ore(tier.DefaultOre).DisplayName}/min");
            UiTextDisabled(tier.Description);
            if (canAfford)
            {
                if (OrangeSmallButton($"HIRE {tier.Title.ToUpperInvariant()}##hire_{tier.Id}"))
                    _engine.HireForemanCrew(tier.Id);
            }
            else
            {
                UiTextDisabled($"Need {GameEngine.FormatCr(hireCost - s.Credits)} more to hire this crew.");
            }
            ImGui.EndChild();
            ImGui.Spacing();
        }

        ImGui.EndChild();
    }

    private static Vector4 SlotAccentColor(ModuleSlotType slot) => slot switch
    {
        ModuleSlotType.High => new Vector4(0.000f, 0.471f, 0.831f, 1f),
        ModuleSlotType.Mid  => new Vector4(0.22f, 0.74f, 0.97f, 1f),
        _                   => new Vector4(0.76f, 0.52f, 1.00f, 1f)
    };

    private static string FormatModuleShortStat(ModuleDef m) => m.Category switch
    {
        ModuleCategory.MiningLaser or ModuleCategory.StripMiner or ModuleCategory.IceHarvesting
            => $"{m.PowerValue / MathF.Max(1f, m.CycleSeconds):0.1} m3/s",
        ModuleCategory.Turret or ModuleCategory.Missile
            => $"{m.PowerValue / MathF.Max(0.5f, m.CycleSeconds):0.0} DPS",
        ModuleCategory.ShieldBooster => $"+{m.PowerValue:0} SHD",
        ModuleCategory.ArmorRepairer => $"+{m.PowerValue:0} ARM",
        ModuleCategory.Afterburner or ModuleCategory.Microwarpdrive => $"+{m.PowerValue * 100f:0}% SPD",
        ModuleCategory.CapBattery => $"+{m.PowerValue:0} CAP",
        ModuleCategory.MiningUpgrade => $"+{m.PowerValue * 100f:0}% YLD",
        ModuleCategory.WeaponUpgrade => $"+{m.PowerValue * 100f:0}% DMG",
        ModuleCategory.WarpStabilizer => $"+{m.PowerValue:0} STAB",
        _ => m.ShortName
    };

    private void DrawShipLayoutTab(GameState s, float scale)
    {
        var ship = s.ActiveShip;
        var avail = ImGui.GetContentRegionAvail();
        float leftW = avail.X * 0.57f;
        float rightW = avail.X - leftW - 10f * scale;

        // ── LEFT PANE: INTERACTIVE SHIP SCHEMATIC & HARDPOINT DECK ──
        ImGui.BeginChild("##ShipLayoutLeft", new Vector2(leftW, avail.Y), ImGuiChildFlags.None);
        {
            var dl = ImGui.GetWindowDrawList();
            var pMin = ImGui.GetCursorScreenPos();
            var pSize = ImGui.GetContentRegionAvail();
            var pMax = pMin + pSize;

            // Blueprint grid background
            dl.AddRectFilled(pMin, pMax, ImGui.ColorConvertFloat4ToU32(new Vector4(0.05f, 0.065f, 0.095f, 0.96f)), 10f * scale);
            uint gridCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0.14f, 0.26f, 0.38f, 0.20f));
            float step = 28f * scale;
            for (float gx = pMin.X + step; gx < pMax.X; gx += step)
                dl.AddLine(new Vector2(gx, pMin.Y), new Vector2(gx, pMax.Y), gridCol, 1f);
            for (float gy = pMin.Y + step; gy < pMax.Y; gy += step)
                dl.AddLine(new Vector2(pMin.X, gy), new Vector2(pMax.X, gy), gridCol, 1f);

            // Center radar rings + ship hull wireframe
            var shipCenter = new Vector2(pMin.X + pSize.X * 0.5f, pMin.Y + pSize.Y * 0.43f);
            float ringR = MathF.Min(pSize.X, pSize.Y) * 0.24f;
            float pulse = 0.55f + 0.35f * MathF.Sin(_hudTime * 2.2f);
            dl.AddCircle(shipCenter, ringR * 1.15f, ImGui.ColorConvertFloat4ToU32(new Vector4(0.22f, 0.74f, 0.97f, 0.14f)), 48, 1.2f * scale);
            dl.AddCircle(shipCenter, ringR * 0.78f, ImGui.ColorConvertFloat4ToU32(new Vector4(0.000f, 0.471f, 0.831f, 0.18f * pulse)), 40, 1.4f * scale);
            DrawShipIcon(dl, shipCenter, ringR * 0.72f, ship, ImGui.ColorConvertFloat4ToU32(new Vector4(0.95f, 0.60f, 0.22f, 0.42f)), scale);

            dl.AddRect(pMin, pMax, ImGui.ColorConvertFloat4ToU32(new Vector4(0.22f, 0.48f, 0.68f, 0.45f)), 10f * scale, ImDrawFlags.None, 1.3f * scale);
            DrawArcadeCornerTicks(dl, pMin, pMax, ImGui.ColorConvertFloat4ToU32(new Vector4(0.22f, 0.74f, 0.97f, 0.85f)), 12f * scale, 2f * scale);

            // Top schematic title + drag hint
            ImGui.SetCursorScreenPos(new Vector2(pMin.X + 14f * scale, pMin.Y + 10f * scale));
            UiTextColored(new Vector4(0.169f, 0.584f, 0.910f, 1f), $"SHIP SCHEMATIC // {ship.Name.ToUpperInvariant()}");
            ImGui.SameLine();
            UiTextDisabled("   (Drag modules between slots, from Vault/Store, or drop on Vault to unfit)");

            // Partition fitted modules by slot type
            var highFitted = s.Modules.Where(m => GameCatalog.ModuleById.TryGetValue(m.ModuleId, out var d) && d.Slot == ModuleSlotType.High).ToList();
            var midFitted = s.Modules.Where(m => GameCatalog.ModuleById.TryGetValue(m.ModuleId, out var d) && d.Slot == ModuleSlotType.Mid).ToList();
            var lowFitted = s.Modules.Where(m => GameCatalog.ModuleById.TryGetValue(m.ModuleId, out var d) && d.Slot == ModuleSlotType.Low).ToList();

            float bankY = pMin.Y + 42f * scale;
            float bankSpacing = MathF.Max(88f * scale, (pSize.Y - 155f * scale) / 3f);

            DrawHardpointBankRow(dl, s, pMin.X + 16f * scale, bankY, pSize.X - 32f * scale, "HIGH SLOTS", ModuleSlotType.High, ship.HighSlots, highFitted, scale);
            DrawHardpointBankRow(dl, s, pMin.X + 16f * scale, bankY + bankSpacing, pSize.X - 32f * scale, "MID SLOTS", ModuleSlotType.Mid, ship.MidSlots, midFitted, scale);
            DrawHardpointBankRow(dl, s, pMin.X + 16f * scale, bankY + bankSpacing * 2f, pSize.X - 32f * scale, "LOW SLOTS", ModuleSlotType.Low, ship.LowSlots, lowFitted, scale);

            // Bottom Live Telemetry Strip
            float teleY = pMax.Y - 76f * scale;
            var teleMin = new Vector2(pMin.X + 12f * scale, teleY);
            var teleMax = new Vector2(pMax.X - 12f * scale, pMax.Y - 10f * scale);
            dl.AddRectFilled(teleMin, teleMax, ImGui.ColorConvertFloat4ToU32(new Vector4(0.07f, 0.085f, 0.12f, 0.92f)), 7f * scale);
            dl.AddRect(teleMin, teleMax, ImGui.ColorConvertFloat4ToU32(new Vector4(0.24f, 0.28f, 0.36f, 0.8f)), 7f * scale);

            double wpnDps = _engine.ComputeWeaponDps(s);
            double drnDps = _engine.ComputeDroneDps(s);
            double mineRate = _engine.ComputeMiningM3PerSec(s);
            float ehp = s.MaxShield + s.MaxArmor + s.MaxHull;

            ImGui.SetCursorScreenPos(new Vector2(teleMin.X + 12f * scale, teleMin.Y + 8f * scale));
            UiTextColored(new Vector4(0.169f, 0.584f, 0.910f, 1f), $"DPS: {wpnDps + drnDps:0.0}");
            ImGui.SameLine(); UiTextDisabled($" (Wpn {wpnDps:0.0} + Drn {drnDps:0.0})   |   ");
            ImGui.SameLine(); UiTextColored(new Vector4(0.20f, 0.90f, 0.50f, 1f), $"MINING: {mineRate:0.1} m3/s");
            ImGui.SameLine(); UiTextDisabled("   |   ");
            ImGui.SameLine(); UiTextColored(new Vector4(0.22f, 0.74f, 0.97f, 1f), $"EHP: {ehp:N0}");
            ImGui.SameLine(); UiTextDisabled("   |   ");
            ImGui.SameLine(); UiTextColored(new Vector4(0.76f, 0.52f, 1.0f, 1f), $"WARP: {ship.WarpSpeedAu:0.1} AU/s (+{s.PlayerWarpStability()} STAB)");

            ImGui.SetCursorScreenPos(new Vector2(teleMin.X + 12f * scale, teleMin.Y + 32f * scale));
            UiTextDisabled($"SHIELD {s.MaxShield:N0}   •   ARMOR {s.MaxArmor:N0}   •   HULL {s.MaxHull:N0}   •   CAP {s.MaxCapacitor:N0}   •   ORE HOLD {ship.OreHoldM3:N0} m3");
        }
        ImGui.EndChild();

        ImGui.SameLine(0f, 10f * scale);

        // ── RIGHT PANE: MODULE STORE & MODULE VAULT DOCK ──
        var rightStart = ImGui.GetCursorScreenPos();
        ImGui.BeginChild("##ShipLayoutRight", new Vector2(rightW, avail.Y), ImGuiChildFlags.Borders);
        {
            var rdl = ImGui.GetWindowDrawList();
            var rMin = rightStart;
            var rMax = new Vector2(rMin.X + rightW, rMin.Y + avail.Y);

            // Drop-to-Vault overlay when dragging a fitted module over the right pane
            bool draggingFitted = _layoutDragSource == LayoutDragSource.FittedSlot;
            var mouse = ImGui.GetMousePos();
            bool overRight = mouse.X >= rMin.X && mouse.X <= rMax.X && mouse.Y >= rMin.Y && mouse.Y <= rMax.Y;
            if (draggingFitted && overRight)
            {
                rdl.AddRectFilled(rMin, rMax, ImGui.ColorConvertFloat4ToU32(new Vector4(0.95f, 0.45f, 0.12f, 0.16f)), 6f * scale);
                rdl.AddRect(rMin, rMax, ImGui.ColorConvertFloat4ToU32(new Vector4(0.98f, 0.65f, 0.22f, 0.95f)), 6f * scale, ImDrawFlags.None, 2.5f * scale);
                if (!ImGui.IsMouseDown(ImGuiMouseButton.Left) && !_layoutDragDropHandled)
                {
                    _engine.UnfitModule(_layoutDragFromSlotIndex);
                    _layoutDragDropHandled = true;
                }
            }

            // Sub-tab switcher: MODULE STORE | MODULE VAULT
            float subBtnW = (ImGui.GetContentRegionAvail().X - 6f * scale) * 0.5f;
            if (ArcadeToggleButton("MODULE STORE", _fittingRightTab == 0, new Vector4(0.000f, 0.471f, 0.831f, 1f), new Vector2(subBtnW, 30f * scale)))
                _fittingRightTab = 0;
            ImGui.SameLine(0f, 6f * scale);
            if (ArcadeToggleButton($"MODULE VAULT ({s.OwnedModuleIds.Count})", _fittingRightTab == 1, new Vector4(0.22f, 0.74f, 0.97f, 1f), new Vector2(subBtnW, 30f * scale)))
                _fittingRightTab = 1;

            // Slot filter pills
            ImGui.Spacing();
            float pillW = (ImGui.GetContentRegionAvail().X - 18f * scale) * 0.25f;
            if (ArcadeToggleButton("ALL", _fittingSlotFilter == 0, new Vector4(0.75f, 0.78f, 0.85f, 1f), new Vector2(pillW, 22f * scale))) _fittingSlotFilter = 0;
            ImGui.SameLine(0f, 6f * scale);
            if (ArcadeToggleButton("HIGH", _fittingSlotFilter == 1, SlotAccentColor(ModuleSlotType.High), new Vector2(pillW, 22f * scale))) _fittingSlotFilter = 1;
            ImGui.SameLine(0f, 6f * scale);
            if (ArcadeToggleButton("MID", _fittingSlotFilter == 2, SlotAccentColor(ModuleSlotType.Mid), new Vector2(pillW, 22f * scale))) _fittingSlotFilter = 2;
            ImGui.SameLine(0f, 6f * scale);
            if (ArcadeToggleButton("LOW", _fittingSlotFilter == 3, SlotAccentColor(ModuleSlotType.Low), new Vector2(pillW, 22f * scale))) _fittingSlotFilter = 3;

            if (_fittingRightTab == 0)
            {
                ImGui.Checkbox("Show All Modules (Unfiltered)##showallmod", ref _showAllModulesFilter);
            }
            else if (draggingFitted)
            {
                UiTextColored(new Vector4(0.169f, 0.584f, 0.910f, 1f), "DROP HERE TO UNFIT MODULE INTO VAULT");
            }
            ImGui.Separator();

            if (_fittingRightTab == 1)
            {
                // VAULT LIST
                ImGui.BeginChild("##VaultScrollList", Vector2.Zero, ImGuiChildFlags.None);
                if (s.OwnedModuleIds.Count == 0)
                {
                    UiTextDisabled("Module Vault is empty.");
                    UiTextDisabled("Drag fitted modules here or buy spares (+ VAULT) from the Store.");
                }
                else
                {
                    var grouped = s.OwnedModuleIds.GroupBy(id => id).ToList();
                    foreach (var g in grouped)
                    {
                        if (!GameCatalog.ModuleById.TryGetValue(g.Key, out var vd)) continue;
                        if (!MatchesSlotFilter(vd.Slot)) continue;
                        DrawModuleDockCard(s, vd, isVault: true, vaultQty: g.Count(), isUpgrade: false, scale: scale);
                    }
                }
                ImGui.EndChild();
            }
            else
            {
                // STORE LIST
                float fittedMiningYield = s.Modules.Count == 0 ? 0f : s.Modules.Max(m => GameCatalog.ModuleById.TryGetValue(m.ModuleId, out var d) && (d.Category == ModuleCategory.MiningLaser || d.Category == ModuleCategory.StripMiner) ? (d.PowerValue / Math.Max(1f, d.CycleSeconds)) : 0f);
                float fittedDps = s.Modules.Count == 0 ? 0f : s.Modules.Max(m => GameCatalog.ModuleById.TryGetValue(m.ModuleId, out var d) && (d.Category == ModuleCategory.Turret || d.Category == ModuleCategory.Missile) ? (d.PowerValue / Math.Max(0.5f, d.CycleSeconds)) : 0f);
                float fittedShieldBoost = s.Modules.Count == 0 ? 0f : s.Modules.Max(m => GameCatalog.ModuleById.TryGetValue(m.ModuleId, out var d) && d.Category == ModuleCategory.ShieldBooster ? d.PowerValue : 0f);

                bool isMiningShip = ship.ShipClass is ShipClass.MiningFrigate or ShipClass.MiningBarge or ShipClass.Exhumer;
                bool isCombatShip = ship.ShipClass is ShipClass.Corvette or ShipClass.Frigate or ShipClass.Destroyer or ShipClass.Cruiser or ShipClass.Battlecruiser or ShipClass.Battleship or ShipClass.Dreadnought;

                ImGui.BeginChild("##StoreScrollList", Vector2.Zero, ImGuiChildFlags.None);
                foreach (var mod in GameCatalog.Modules)
                {
                    if (!MatchesSlotFilter(mod.Slot)) continue;
                    if (!_showAllModulesFilter)
                    {
                        if (isMiningShip && mod.Category is ModuleCategory.Turret or ModuleCategory.Missile or ModuleCategory.WarpStabilizer)
                            continue;
                        if (isCombatShip && mod.Category is ModuleCategory.MiningLaser or ModuleCategory.StripMiner or ModuleCategory.MiningUpgrade)
                            continue;
                    }

                    bool isUpgrade = false;
                    if (mod.Category is ModuleCategory.MiningLaser or ModuleCategory.StripMiner)
                        isUpgrade = (mod.PowerValue / Math.Max(1f, mod.CycleSeconds)) > fittedMiningYield + 0.1f;
                    else if (mod.Category is ModuleCategory.Turret or ModuleCategory.Missile)
                        isUpgrade = (mod.PowerValue / Math.Max(0.5f, mod.CycleSeconds)) > fittedDps + 0.5f;
                    else if (mod.Category == ModuleCategory.ShieldBooster)
                        isUpgrade = mod.PowerValue > fittedShieldBoost + 1f;

                    DrawModuleDockCard(s, mod, isVault: false, vaultQty: 0, isUpgrade: isUpgrade, scale: scale);
                }
                ImGui.EndChild();
            }
        }
        ImGui.EndChild();
    }

    private bool MatchesSlotFilter(ModuleSlotType slot) => _fittingSlotFilter switch
    {
        1 => slot == ModuleSlotType.High,
        2 => slot == ModuleSlotType.Mid,
        3 => slot == ModuleSlotType.Low,
        _ => true
    };

    private static bool ArcadeToggleButton(string label, bool active, Vector4 accent, Vector2 size)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, active ? new Vector4(accent.X * 0.28f, accent.Y * 0.28f, accent.Z * 0.28f, 0.98f) : new Vector4(0.11f, 0.12f, 0.16f, 0.95f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(accent.X * 0.38f, accent.Y * 0.38f, accent.Z * 0.38f, 1f));
        ImGui.PushStyleColor(ImGuiCol.Border, active ? accent : new Vector4(0.24f, 0.26f, 0.32f, 0.9f));
        ImGui.PushStyleColor(ImGuiCol.Text, active ? new Vector4(0.98f, 0.98f, 1f, 1f) : new Vector4(0.70f, 0.74f, 0.80f, 1f));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, active ? 1.6f : 1.0f);
        bool clicked = ImGui.Button(label, size);
        ImGui.PopStyleVar();
        ImGui.PopStyleColor(4);
        return clicked;
    }

    private void DrawHardpointBankRow(
        ImDrawListPtr dl, GameState s, float x, float y, float width,
        string bankLabel, ModuleSlotType slotType, int maxSlots, List<FittedModuleState> fitted, float scale)
    {
        var accent = SlotAccentColor(slotType);
        uint accentU32 = ImGui.ColorConvertFloat4ToU32(accent);

        ImGui.SetCursorScreenPos(new Vector2(x, y));
        UiTextColored(accent, $"{bankLabel}  [{fitted.Count}/{maxSlots}]");

        float slotSize = MathF.Min(70f * scale, (width - 10f * scale * Math.Max(1, maxSlots - 1)) / Math.Max(1, maxSlots));
        slotSize = MathF.Max(52f * scale, slotSize);
        float gap = 10f * scale;
        float totalW = maxSlots * slotSize + Math.Max(0, maxSlots - 1) * gap;
        float startX = x + (width - totalW) * 0.5f;
        float slotY = y + 20f * scale;

        bool isDraggingCompatible = _layoutDragSource != LayoutDragSource.None && _layoutDragSlotType == slotType;
        var mouse = ImGui.GetMousePos();

        for (int i = 0; i < maxSlots; i++)
        {
            var sMin = new Vector2(startX + i * (slotSize + gap), slotY);
            var sMax = new Vector2(sMin.X + slotSize, sMin.Y + slotSize);
            var fm = i < fitted.Count ? fitted[i] : null;
            ModuleDef? def = fm != null && GameCatalog.ModuleById.TryGetValue(fm.ModuleId, out var md) ? md : null;
            bool hovered = mouse.X >= sMin.X && mouse.X <= sMax.X && mouse.Y >= sMin.Y && mouse.Y <= sMax.Y;

            ImGui.SetCursorScreenPos(sMin);
            ImGui.InvisibleButton($"##Hardpoint_{slotType}_{i}", new Vector2(slotSize, slotSize));

            // Start drag from occupied slot
            if (fm != null && def != null && ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 5f) && _layoutDragSource == LayoutDragSource.None)
            {
                _layoutDragSource = LayoutDragSource.FittedSlot;
                _layoutDragModuleId = def.Id;
                _layoutDragFromSlotIndex = fm.SlotIndex;
                _layoutDragSlotType = def.Slot;
                _layoutDragDropHandled = false;
            }

            // Right-click inspect
            if (fm != null && def != null && ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                _inspectedModuleId = def.Id;
                _inspectedModuleSlotIndex = fm.SlotIndex;
                _inspectedModulePos = ImGui.GetMousePos();
            }

            // Drop handling
            if (isDraggingCompatible && hovered && !ImGui.IsMouseDown(ImGuiMouseButton.Left) && !_layoutDragDropHandled)
            {
                if (_layoutDragSource == LayoutDragSource.FittedSlot && fm != null && fm.SlotIndex != _layoutDragFromSlotIndex)
                {
                    _engine.ReorderModule(_layoutDragFromSlotIndex, fm.SlotIndex);
                    _layoutDragDropHandled = true;
                }
                else if (_layoutDragSource == LayoutDragSource.Vault && _layoutDragModuleId != null)
                {
                    _engine.FitModuleFromVaultToSlot(_layoutDragModuleId, fm?.SlotIndex ?? -1);
                    _layoutDragDropHandled = true;
                }
                else if (_layoutDragSource == LayoutDragSource.Store && _layoutDragModuleId != null)
                {
                    _engine.BuyAndFitModuleToSlot(_layoutDragModuleId, fm?.SlotIndex ?? -1);
                    _layoutDragDropHandled = true;
                }
            }

            // Visual socket rendering
            uint bgCol;
            uint borderCol;
            if (isDraggingCompatible && hovered)
            {
                bgCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0.12f, 0.42f, 0.24f, 0.92f));
                borderCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0.20f, 0.95f, 0.50f, 1f));
            }
            else if (isDraggingCompatible)
            {
                float glow = 0.55f + 0.45f * MathF.Sin(_hudTime * 6f);
                bgCol = ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X * 0.22f, accent.Y * 0.22f, accent.Z * 0.22f, 0.85f));
                borderCol = ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, glow));
            }
            else if (def != null)
            {
                bgCol = ImGui.ColorConvertFloat4ToU32(hovered ? new Vector4(0.15f, 0.17f, 0.23f, 0.96f) : new Vector4(0.10f, 0.12f, 0.17f, 0.94f));
                borderCol = hovered ? ImGui.ColorConvertFloat4ToU32(new Vector4(0.98f, 0.72f, 0.28f, 1f)) : accentU32;
            }
            else
            {
                bgCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0.06f, 0.075f, 0.11f, 0.72f));
                borderCol = ImGui.ColorConvertFloat4ToU32(new Vector4(0.24f, 0.28f, 0.36f, 0.65f));
            }

            dl.AddRectFilled(sMin, sMax, bgCol, 8f * scale);
            dl.AddRect(sMin, sMax, borderCol, 8f * scale, ImDrawFlags.None, (def != null || isDraggingCompatible ? 1.8f : 1.0f) * scale);

            if (def != null && fm != null)
            {
                var catCol = GetModuleAccentColor(def.Category);
                DrawModuleIcon(dl, new Vector2((sMin.X + sMax.X) * 0.5f, sMin.Y + slotSize * 0.40f), slotSize * 0.24f, def.Category, catCol, scale);

                var lblSz = ImGui.CalcTextSize(def.ShortName);
                dl.AddText(new Vector2((sMin.X + sMax.X - lblSz.X) * 0.5f, sMax.Y - 18f * scale),
                    ImGui.ColorConvertFloat4ToU32(new Vector4(0.95f, 0.96f, 0.99f, 1f)), def.ShortName);

                // Quick unfit 'x' badge in top-right when hovered
                if (hovered && _layoutDragSource == LayoutDragSource.None)
                {
                    var xPos = new Vector2(sMax.X - 16f * scale, sMin.Y + 2f * scale);
                    ImGui.SetCursorScreenPos(xPos);
                    ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.75f, 0.18f, 0.18f, 0.92f));
                    ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.95f, 0.25f, 0.25f, 1f));
                    if (ImGui.SmallButton($"x##unfit_x_{fm.SlotIndex}"))
                        _engine.UnfitModule(fm.SlotIndex);
                    ImGui.PopStyleColor(2);
                }

                if (hovered && _layoutDragSource == LayoutDragSource.None)
                {
                    ImGui.BeginTooltip();
                    UiTextColored(accent, $"[{def.Slot}] {def.Name}");
                    UiTextDisabled(def.Description);
                    UiTextColored(new Vector4(0.20f, 0.90f, 0.50f, 1f), $"{FormatModuleShortStat(def)}  |  Drag to swap or drop on Vault to unfit");
                    ImGui.EndTooltip();
                }
            }
            else
            {
                string emptyLbl = isDraggingCompatible ? "DROP" : "EMPTY";
                var lblSz = ImGui.CalcTextSize(emptyLbl);
                dl.AddText(new Vector2((sMin.X + sMax.X - lblSz.X) * 0.5f, (sMin.Y + sMax.Y - lblSz.Y) * 0.5f),
                    ImGui.ColorConvertFloat4ToU32(isDraggingCompatible ? new Vector4(0.20f, 0.95f, 0.50f, 1f) : new Vector4(0.42f, 0.46f, 0.55f, 0.85f)),
                    emptyLbl);
            }
        }
    }

    private void DrawModuleDockCard(GameState s, ModuleDef mod, bool isVault, int vaultQty, bool isUpgrade, float scale)
    {
        var dl = ImGui.GetWindowDrawList();
        var pMin = ImGui.GetCursorScreenPos();
        float cardW = ImGui.GetContentRegionAvail().X;
        float cardH = 56f * scale;
        var pMax = new Vector2(pMin.X + cardW, pMin.Y + cardH);
        var accent = SlotAccentColor(mod.Slot);
        var catCol = GetModuleAccentColor(mod.Category);

        // Drag handle covers the left portion of the card
        ImGui.InvisibleButton($"##DockModDrag_{(isVault ? "v" : "s")}_{mod.Id}", new Vector2(cardW - 125f * scale, cardH));
        bool hovered = ImGui.IsItemHovered();
        if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 5f) && _layoutDragSource == LayoutDragSource.None)
        {
            _layoutDragSource = isVault ? LayoutDragSource.Vault : LayoutDragSource.Store;
            _layoutDragModuleId = mod.Id;
            _layoutDragFromSlotIndex = -1;
            _layoutDragSlotType = mod.Slot;
            _layoutDragDropHandled = false;
        }
        if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
        {
            _inspectedModuleId = mod.Id;
            _inspectedModuleSlotIndex = -1;
            _inspectedModulePos = ImGui.GetMousePos();
        }
        if (hovered && _layoutDragSource == LayoutDragSource.None)
        {
            ImGui.BeginTooltip();
            UiTextColored(accent, $"[{mod.Slot}] {mod.Name}");
            UiTextDisabled(mod.Description);
            UiTextColored(new Vector4(0.169f, 0.584f, 0.910f, 1f), "Drag onto a ship slot to attach!");
            ImGui.EndTooltip();
        }

        // Card background & left accent bar
        dl.AddRectFilled(pMin, pMax, ImGui.ColorConvertFloat4ToU32(hovered ? new Vector4(0.14f, 0.16f, 0.21f, 0.96f) : new Vector4(0.09f, 0.105f, 0.14f, 0.94f)), 7f * scale);
        dl.AddRect(pMin, pMax, ImGui.ColorConvertFloat4ToU32(hovered ? accent : new Vector4(0.22f, 0.25f, 0.32f, 0.85f)), 7f * scale);
        dl.AddRectFilled(pMin, new Vector2(pMin.X + 4f * scale, pMax.Y), ImGui.ColorConvertFloat4ToU32(isUpgrade ? new Vector4(0.20f, 0.90f, 0.48f, 1f) : accent), 3f * scale);

        // Icon box
        var icMin = new Vector2(pMin.X + 10f * scale, pMin.Y + 8f * scale);
        var icMax = new Vector2(icMin.X + 40f * scale, icMin.Y + 40f * scale);
        dl.AddRectFilled(icMin, icMax, ImGui.ColorConvertFloat4ToU32(new Vector4(0.06f, 0.07f, 0.10f, 0.95f)), 6f * scale);
        dl.AddRect(icMin, icMax, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, 0.55f)), 6f * scale);
        DrawModuleIcon(dl, (icMin + icMax) * 0.5f, 13f * scale, mod.Category, catCol, scale);

        // Text info
        float tx = icMax.X + 9f * scale;
        string title = isVault ? $"{mod.Name} x{vaultQty}" : mod.Name;
        dl.AddText(new Vector2(tx, pMin.Y + 9f * scale), ImGui.ColorConvertFloat4ToU32(new Vector4(0.96f, 0.97f, 1f, 1f)), title);
        string sub = $"{mod.Slot.ToString().ToUpperInvariant()} • {FormatModuleShortStat(mod)}" + (isUpgrade ? " • UPGRADE" : "");
        dl.AddText(new Vector2(tx, pMin.Y + 29f * scale), ImGui.ColorConvertFloat4ToU32(isUpgrade ? new Vector4(0.20f, 0.90f, 0.48f, 1f) : new Vector4(0.65f, 0.70f, 0.78f, 1f)), sub);

        // Right-side action buttons
        ImGui.SetCursorScreenPos(new Vector2(pMax.X - 118f * scale, pMin.Y + 7f * scale));
        if (isVault)
        {
            long sellPrice = Math.Max(1_000L, (long)Math.Round(mod.Price * 0.70));
            if (OrangeSmallButton($"FIT##vfit_{mod.Id}")) { _engine.FitModuleFromVault(mod.Id); }
            ImGui.SetCursorScreenPos(new Vector2(pMax.X - 118f * scale, pMin.Y + 30f * scale));
            if (DangerSmallButton($"SELL {GameEngine.FormatCr(sellPrice)}##vsell_{mod.Id}")) { _engine.SellVaultModule(mod.Id); }
        }
        else
        {
            if (OrangeSmallButton($"FIT {GameEngine.FormatCr(mod.Price)}##sfit_{mod.Id}")) { _engine.BuyAndFitModule(mod.Id); }
            ImGui.SetCursorScreenPos(new Vector2(pMax.X - 118f * scale, pMin.Y + 30f * scale));
            if (ImGui.SmallButton($"+ VAULT##sv_{mod.Id}")) { _engine.BuyModuleToVault(mod.Id); }
        }

        ImGui.SetCursorScreenPos(new Vector2(pMin.X, pMax.Y + 6f * scale));
        ImGui.Dummy(Vector2.Zero);
    }

    private void DrawLayoutDragGhost(float scale)
    {
        if (_layoutDragModuleId == null || !GameCatalog.ModuleById.TryGetValue(_layoutDragModuleId, out var mod)) return;
        var fg = ImGui.GetForegroundDrawList();
        var m = ImGui.GetMousePos();
        float sz = 62f * scale;
        var gMin = new Vector2(m.X - sz * 0.5f, m.Y - sz * 0.5f);
        var gMax = new Vector2(m.X + sz * 0.5f, m.Y + sz * 0.5f);
        var accent = SlotAccentColor(mod.Slot);
        var catCol = GetModuleAccentColor(mod.Category);

        fg.AddRectFilled(gMin, gMax, ImGui.ColorConvertFloat4ToU32(new Vector4(0.08f, 0.10f, 0.16f, 0.92f)), 8f * scale);
        fg.AddRect(gMin, gMax, ImGui.ColorConvertFloat4ToU32(accent), 8f * scale, ImDrawFlags.None, 2.2f * scale);
        DrawModuleIcon(fg, new Vector2(m.X, gMin.Y + sz * 0.40f), sz * 0.25f, mod.Category, catCol, scale);
        var lblSz = ImGui.CalcTextSize(mod.ShortName);
        fg.AddText(new Vector2(m.X - lblSz.X * 0.5f, gMax.Y - 17f * scale), ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, 1f)), mod.ShortName);
    }

    private static void DrawShipIcon(ImDrawListPtr dl, Vector2 c, float r, ShipDef ship, uint col, float scale)
    {
        float th = MathF.Max(1.4f, 1.8f * scale);
        uint hullFill = ImGui.ColorConvertFloat4ToU32(new Vector4(0.14f, 0.16f, 0.21f, 0.95f));
        uint panelFill = ImGui.ColorConvertFloat4ToU32(new Vector4(0.22f, 0.25f, 0.32f, 0.95f));
        uint cockpit = ImGui.ColorConvertFloat4ToU32(new Vector4(0.22f, 0.85f, 0.98f, 0.95f));
        uint engine = ImGui.ColorConvertFloat4ToU32(new Vector4(0.98f, 0.56f, 0.16f, 0.95f));
        uint cryoGlow = ImGui.ColorConvertFloat4ToU32(new Vector4(0.45f, 0.92f, 1.0f, 0.95f));

        // Subtle icon badge background
        dl.AddRectFilled(new Vector2(c.X - r * 1.15f, c.Y - r * 1.15f), new Vector2(c.X + r * 1.15f, c.Y + r * 1.15f),
            ImGui.ColorConvertFloat4ToU32(new Vector4(0.06f, 0.07f, 0.10f, 0.85f)), 6f * scale);
        dl.AddRect(new Vector2(c.X - r * 1.15f, c.Y - r * 1.15f), new Vector2(c.X + r * 1.15f, c.Y + r * 1.15f),
            ImGui.ColorConvertFloat4ToU32(new Vector4(0.30f, 0.34f, 0.42f, 0.45f)), 6f * scale, ImDrawFlags.None, 1f);

        Vector2 P(float x, float y) => new Vector2(c.X + x * r, c.Y + y * r);

        switch (ship.Id)
        {
            case "barge_frostbite":
                // Twin-prong cryo-barge with icy cyan cryo tanks
                dl.AddRectFilled(P(-0.78f, -0.88f), P(-0.34f, 0.72f), hullFill, 3f);
                dl.AddRectFilled(P(0.34f, -0.88f), P(0.78f, 0.72f), hullFill, 3f);
                dl.AddRectFilled(P(-0.36f, -0.18f), P(0.36f, 0.62f), panelFill, 3f);
                dl.AddRect(P(-0.78f, -0.88f), P(-0.34f, 0.72f), col, 3f, ImDrawFlags.None, th);
                dl.AddRect(P(0.34f, -0.88f), P(0.78f, 0.72f), col, 3f, ImDrawFlags.None, th);
                dl.AddRect(P(-0.36f, -0.18f), P(0.36f, 0.62f), col, 3f, ImDrawFlags.None, th);
                dl.AddRectFilled(P(-0.66f, -0.45f), P(-0.46f, 0.35f), cryoGlow, 2f);
                dl.AddRectFilled(P(0.46f, -0.45f), P(0.66f, 0.35f), cryoGlow, 2f);
                dl.AddCircleFilled(P(0f, 0.15f), r * 0.16f, cockpit);
                dl.AddRectFilled(P(-0.62f, 0.72f), P(-0.48f, 0.88f), cryoGlow);
                dl.AddRectFilled(P(0.48f, 0.72f), P(0.62f, 0.88f), cryoGlow);
                break;

            case "corvette_drifter":
                // Compact dart scout
                dl.AddTriangleFilled(P(0f, -0.92f), P(0.68f, 0.65f), P(-0.68f, 0.65f), hullFill);
                dl.AddTriangle(P(0f, -0.92f), P(0.68f, 0.65f), P(-0.68f, 0.65f), col, th);
                dl.AddTriangleFilled(P(0f, -0.45f), P(0.22f, 0.15f), P(-0.22f, 0.15f), cockpit);
                dl.AddRectFilled(P(-0.18f, 0.65f), P(0.18f, 0.85f), engine);
                break;

            case "miner_prospector":
                // Forked mining frigate (Sifter)
                dl.AddRectFilled(P(-0.56f, -0.82f), P(-0.22f, 0.12f), hullFill, 2f);
                dl.AddRectFilled(P(0.22f, -0.82f), P(0.56f, 0.12f), hullFill, 2f);
                dl.AddRectFilled(P(-0.62f, 0.05f), P(0.62f, 0.72f), panelFill, 4f);
                dl.AddRect(P(-0.56f, -0.82f), P(-0.22f, 0.12f), col, 2f, ImDrawFlags.None, th);
                dl.AddRect(P(0.22f, -0.82f), P(0.56f, 0.12f), col, 2f, ImDrawFlags.None, th);
                dl.AddRect(P(-0.62f, 0.05f), P(0.62f, 0.72f), col, 4f, ImDrawFlags.None, th);
                dl.AddRectFilled(P(-0.22f, 0.20f), P(0.22f, 0.45f), cockpit, 2f);
                dl.AddRectFilled(P(-0.42f, 0.72f), P(-0.18f, 0.88f), engine);
                dl.AddRectFilled(P(0.18f, 0.72f), P(0.42f, 0.88f), engine);
                break;

            case "combat_viper":
                // Sleek swept-wing interceptor
                dl.AddTriangleFilled(P(0f, -0.96f), P(0.90f, 0.58f), P(0f, 0.25f), hullFill);
                dl.AddTriangleFilled(P(0f, -0.96f), P(-0.90f, 0.58f), P(0f, 0.25f), hullFill);
                dl.AddQuadFilled(P(0f, -0.96f), P(0.26f, 0.65f), P(0f, 0.80f), P(-0.26f, 0.65f), panelFill);
                dl.AddLine(P(0f, -0.96f), P(0.90f, 0.58f), col, th);
                dl.AddLine(P(0f, -0.96f), P(-0.90f, 0.58f), col, th);
                dl.AddLine(P(0.90f, 0.58f), P(0.24f, 0.35f), col, th);
                dl.AddLine(P(-0.90f, 0.58f), P(-0.24f, 0.35f), col, th);
                dl.AddTriangleFilled(P(0f, -0.45f), P(0.14f, 0.05f), P(-0.14f, 0.05f), cockpit);
                dl.AddRectFilled(P(-0.22f, 0.66f), P(-0.06f, 0.88f), engine);
                dl.AddRectFilled(P(0.06f, 0.66f), P(0.22f, 0.88f), engine);
                break;

            case "explorer_specter":
                // Stealth crescent / chevron covert frigate
                dl.AddTriangleFilled(P(0f, -0.88f), P(0.94f, 0.45f), P(0f, 0.05f), hullFill);
                dl.AddTriangleFilled(P(0f, -0.88f), P(-0.94f, 0.45f), P(0f, 0.05f), hullFill);
                dl.AddLine(P(0f, -0.88f), P(0.94f, 0.45f), col, th);
                dl.AddLine(P(0f, -0.88f), P(-0.94f, 0.45f), col, th);
                dl.AddLine(P(0.94f, 0.45f), P(0f, 0.05f), col, th);
                dl.AddLine(P(-0.94f, 0.45f), P(0f, 0.05f), col, th);
                dl.AddCircleFilled(P(0f, -0.32f), r * 0.16f, cockpit);
                dl.AddCircle(P(0f, -0.32f), r * 0.34f, cryoGlow, 12, 1.1f);
                dl.AddRectFilled(P(-0.14f, 0.10f), P(0.14f, 0.32f), cryoGlow);
                break;

            case "miner_harvester":
                // Tri-prong heavy mining frigate
                dl.AddRectFilled(P(-0.74f, -0.78f), P(-0.44f, 0.55f), hullFill, 2f);
                dl.AddRectFilled(P(0.44f, -0.78f), P(0.74f, 0.55f), hullFill, 2f);
                dl.AddRectFilled(P(-0.18f, -0.88f), P(0.18f, 0.70f), panelFill, 2f);
                dl.AddRectFilled(P(-0.68f, 0.15f), P(0.68f, 0.72f), hullFill, 3f);
                dl.AddRect(P(-0.74f, -0.78f), P(-0.44f, 0.55f), col, 2f, ImDrawFlags.None, th);
                dl.AddRect(P(0.44f, -0.78f), P(0.74f, 0.55f), col, 2f, ImDrawFlags.None, th);
                dl.AddRect(P(-0.18f, -0.88f), P(0.18f, 0.70f), col, 2f, ImDrawFlags.None, th);
                dl.AddRectFilled(P(-0.14f, 0.22f), P(0.14f, 0.48f), cockpit);
                dl.AddRectFilled(P(-0.55f, 0.72f), P(-0.30f, 0.88f), engine);
                dl.AddRectFilled(P(0.30f, 0.72f), P(0.55f, 0.88f), engine);
                break;

            case "combat_talon":
                // Twin-boom gunship destroyer with 4 forward barrels
                dl.AddQuadFilled(P(0f, -0.82f), P(0.84f, 0.35f), P(0.46f, 0.76f), P(-0.46f, 0.76f), hullFill);
                dl.AddTriangleFilled(P(0f, -0.82f), P(-0.84f, 0.35f), P(-0.46f, 0.76f), hullFill);
                dl.AddLine(P(-0.48f, -0.94f), P(-0.48f, -0.20f), col, th * 1.1f);
                dl.AddLine(P(0.48f, -0.94f), P(0.48f, -0.20f), col, th * 1.1f);
                dl.AddLine(P(-0.22f, -0.98f), P(-0.22f, -0.40f), col, th);
                dl.AddLine(P(0.22f, -0.98f), P(0.22f, -0.40f), col, th);
                dl.AddQuad(P(0f, -0.82f), P(0.84f, 0.35f), P(0.46f, 0.76f), P(-0.46f, 0.76f), col, th);
                dl.AddLine(P(0f, -0.82f), P(-0.84f, 0.35f), col, th);
                dl.AddLine(P(-0.84f, 0.35f), P(-0.46f, 0.76f), col, th);
                dl.AddRectFilled(P(-0.16f, -0.10f), P(0.16f, 0.25f), cockpit, 2f);
                dl.AddRectFilled(P(-0.36f, 0.76f), P(-0.12f, 0.90f), engine);
                dl.AddRectFilled(P(0.12f, 0.76f), P(0.36f, 0.90f), engine);
                break;

            case "hauler_mammoth":
                // Long heavy industrial freighter with modular cargo pods
                dl.AddRectFilled(P(-0.30f, -0.90f), P(0.30f, 0.80f), panelFill, 3f);
                dl.AddRectFilled(P(-0.74f, -0.58f), P(-0.32f, -0.20f), hullFill, 2f);
                dl.AddRectFilled(P(0.32f, -0.58f), P(0.74f, -0.20f), hullFill, 2f);
                dl.AddRectFilled(P(-0.74f, -0.10f), P(-0.32f, 0.28f), hullFill, 2f);
                dl.AddRectFilled(P(0.32f, -0.10f), P(0.74f, 0.28f), hullFill, 2f);
                dl.AddRect(P(-0.30f, -0.90f), P(0.30f, 0.80f), col, 3f, ImDrawFlags.None, th);
                dl.AddRect(P(-0.74f, -0.58f), P(-0.32f, -0.20f), col, 2f, ImDrawFlags.None, th * 0.9f);
                dl.AddRect(P(0.32f, -0.58f), P(0.74f, -0.20f), col, 2f, ImDrawFlags.None, th * 0.9f);
                dl.AddRect(P(-0.74f, -0.10f), P(-0.32f, 0.28f), col, 2f, ImDrawFlags.None, th * 0.9f);
                dl.AddRect(P(0.32f, -0.10f), P(0.74f, 0.28f), col, 2f, ImDrawFlags.None, th * 0.9f);
                dl.AddRectFilled(P(-0.18f, -0.82f), P(0.18f, -0.62f), cockpit);
                dl.AddRectFilled(P(-0.28f, 0.80f), P(0.28f, 0.94f), engine);
                break;

            case "barge_excavator":
                // Heavy armored twin-boom mining barge
                dl.AddRectFilled(P(-0.76f, -0.86f), P(-0.32f, 0.72f), hullFill, 3f);
                dl.AddRectFilled(P(0.32f, -0.86f), P(0.76f, 0.72f), hullFill, 3f);
                dl.AddRectFilled(P(-0.34f, -0.20f), P(0.34f, 0.66f), panelFill, 3f);
                dl.AddRect(P(-0.76f, -0.86f), P(-0.32f, 0.72f), col, 3f, ImDrawFlags.None, th);
                dl.AddRect(P(0.32f, -0.86f), P(0.76f, 0.72f), col, 3f, ImDrawFlags.None, th);
                dl.AddRect(P(-0.34f, -0.20f), P(0.34f, 0.66f), col, 3f, ImDrawFlags.None, th);
                dl.AddRectFilled(P(-0.18f, 0.05f), P(0.18f, 0.35f), cockpit, 2f);
                dl.AddRectFilled(P(-0.62f, 0.72f), P(-0.42f, 0.90f), engine);
                dl.AddRectFilled(P(0.42f, 0.72f), P(0.62f, 0.90f), engine);
                break;

            case "combat_valkyrie":
                // Sleek elongated cruiser (Corsair)
                dl.AddTriangleFilled(P(0f, -0.96f), P(0.32f, 0.76f), P(-0.32f, 0.76f), panelFill);
                dl.AddTriangleFilled(P(0f, -0.35f), P(0.92f, 0.35f), P(0.25f, 0.55f), hullFill);
                dl.AddTriangleFilled(P(0f, -0.35f), P(-0.92f, 0.35f), P(-0.25f, 0.55f), hullFill);
                dl.AddTriangle(P(0f, -0.96f), P(0.32f, 0.76f), P(-0.32f, 0.76f), col, th);
                dl.AddLine(P(0.20f, -0.20f), P(0.92f, 0.35f), col, th);
                dl.AddLine(P(0.92f, 0.35f), P(0.28f, 0.55f), col, th);
                dl.AddLine(P(-0.20f, -0.20f), P(-0.92f, 0.35f), col, th);
                dl.AddLine(P(-0.92f, 0.35f), P(-0.28f, 0.55f), col, th);
                dl.AddRectFilled(P(-0.10f, -0.40f), P(0.10f, -0.05f), cockpit);
                dl.AddRectFilled(P(-0.26f, 0.76f), P(-0.10f, 0.92f), engine);
                dl.AddRectFilled(P(-0.06f, 0.76f), P(0.06f, 0.94f), engine);
                dl.AddRectFilled(P(0.10f, 0.76f), P(0.26f, 0.92f), engine);
                break;

            case "barge_vanguard":
                // Wide tri-boom armored void-barge
                dl.AddRectFilled(P(-0.84f, -0.82f), P(-0.46f, 0.74f), hullFill, 3f);
                dl.AddRectFilled(P(0.46f, -0.82f), P(0.84f, 0.74f), hullFill, 3f);
                dl.AddRectFilled(P(-0.22f, -0.90f), P(0.22f, 0.74f), panelFill, 3f);
                dl.AddRectFilled(P(-0.55f, 0.05f), P(0.55f, 0.68f), hullFill, 3f);
                dl.AddRect(P(-0.84f, -0.82f), P(-0.46f, 0.74f), col, 3f, ImDrawFlags.None, th);
                dl.AddRect(P(0.46f, -0.82f), P(0.84f, 0.74f), col, 3f, ImDrawFlags.None, th);
                dl.AddRect(P(-0.22f, -0.90f), P(0.22f, 0.74f), col, 3f, ImDrawFlags.None, th);
                dl.AddRectFilled(P(-0.14f, 0.15f), P(0.14f, 0.45f), cockpit);
                dl.AddRectFilled(P(-0.72f, 0.74f), P(-0.54f, 0.90f), engine);
                dl.AddRectFilled(P(-0.10f, 0.74f), P(0.10f, 0.90f), engine);
                dl.AddRectFilled(P(0.54f, 0.74f), P(0.72f, 0.90f), engine);
                break;

            case "combat_bastion":
                // Broad-shouldered battlecruiser
                dl.AddQuadFilled(P(0f, -0.96f), P(0.92f, 0.10f), P(0.54f, 0.80f), P(-0.54f, 0.80f), hullFill);
                dl.AddTriangleFilled(P(0f, -0.96f), P(-0.92f, 0.10f), P(-0.54f, 0.80f), hullFill);
                dl.AddRectFilled(P(-0.26f, -0.52f), P(0.26f, 0.68f), panelFill, 3f);
                dl.AddQuad(P(0f, -0.96f), P(0.92f, 0.10f), P(0.54f, 0.80f), P(-0.54f, 0.80f), col, th);
                dl.AddLine(P(0f, -0.96f), P(-0.92f, 0.10f), col, th);
                dl.AddLine(P(-0.92f, 0.10f), P(-0.54f, 0.80f), col, th);
                dl.AddRectFilled(P(-0.16f, -0.25f), P(0.16f, 0.10f), cockpit, 2f);
                dl.AddRectFilled(P(-0.40f, 0.80f), P(-0.14f, 0.94f), engine);
                dl.AddRectFilled(P(0.14f, 0.80f), P(0.40f, 0.94f), engine);
                break;

            case "exhumer_sovereign":
                // Quad-boom fortress exhumer
                dl.AddRectFilled(P(-0.88f, -0.78f), P(-0.56f, 0.72f), hullFill, 2f);
                dl.AddRectFilled(P(0.56f, -0.78f), P(0.88f, 0.72f), hullFill, 2f);
                dl.AddRectFilled(P(-0.42f, -0.92f), P(-0.12f, 0.72f), panelFill, 2f);
                dl.AddRectFilled(P(0.12f, -0.92f), P(0.42f, 0.72f), panelFill, 2f);
                dl.AddRectFilled(P(-0.76f, -0.05f), P(0.76f, 0.72f), hullFill, 3f);
                dl.AddRect(P(-0.88f, -0.78f), P(-0.56f, 0.72f), col, 2f, ImDrawFlags.None, th);
                dl.AddRect(P(0.56f, -0.78f), P(0.88f, 0.72f), col, 2f, ImDrawFlags.None, th);
                dl.AddRect(P(-0.42f, -0.92f), P(-0.12f, 0.72f), col, 2f, ImDrawFlags.None, th);
                dl.AddRect(P(0.12f, -0.92f), P(0.42f, 0.72f), col, 2f, ImDrawFlags.None, th);
                dl.AddRectFilled(P(-0.22f, 0.15f), P(0.22f, 0.45f), cockpit, 2f);
                dl.AddRectFilled(P(-0.74f, 0.72f), P(-0.52f, 0.92f), engine);
                dl.AddRectFilled(P(-0.20f, 0.72f), P(0.20f, 0.92f), engine);
                dl.AddRectFilled(P(0.52f, 0.72f), P(0.74f, 0.92f), engine);
                break;

            case "combat_leviathan":
                // Towering wedge flagship battleship (Colossus)
                dl.AddQuadFilled(P(0f, -0.98f), P(0.88f, 0.38f), P(0.56f, 0.84f), P(-0.56f, 0.84f), hullFill);
                dl.AddTriangleFilled(P(0f, -0.98f), P(-0.88f, 0.38f), P(-0.56f, 0.84f), hullFill);
                dl.AddQuadFilled(P(0f, -0.68f), P(0.42f, 0.40f), P(0.30f, 0.74f), P(-0.30f, 0.74f), panelFill);
                dl.AddTriangleFilled(P(0f, -0.68f), P(-0.42f, 0.40f), P(-0.30f, 0.74f), panelFill);
                dl.AddQuad(P(0f, -0.98f), P(0.88f, 0.38f), P(0.56f, 0.84f), P(-0.56f, 0.84f), col, th);
                dl.AddLine(P(0f, -0.98f), P(-0.88f, 0.38f), col, th);
                dl.AddLine(P(-0.88f, 0.38f), P(-0.56f, 0.84f), col, th);
                dl.AddLine(P(0f, -0.90f), P(0f, 0.75f), col, th * 0.8f);
                dl.AddRectFilled(P(-0.18f, 0.05f), P(0.18f, 0.32f), cockpit, 2f);
                dl.AddRectFilled(P(-0.48f, 0.84f), P(-0.30f, 0.96f), engine);
                dl.AddRectFilled(P(-0.20f, 0.84f), P(-0.04f, 0.96f), engine);
                dl.AddRectFilled(P(0.04f, 0.84f), P(0.20f, 0.96f), engine);
                dl.AddRectFilled(P(0.30f, 0.84f), P(0.48f, 0.96f), engine);
                break;

            case "dread_sovereign":
                // Colossal capital dreadnought with split spinal siege lance
                dl.AddRectFilled(P(-0.58f, -0.96f), P(-0.14f, 0.82f), hullFill, 2f);
                dl.AddRectFilled(P(0.14f, -0.96f), P(0.58f, 0.82f), hullFill, 2f);
                dl.AddRectFilled(P(-0.92f, -0.25f), P(0.92f, 0.65f), panelFill, 4f);
                dl.AddRect(P(-0.92f, -0.25f), P(0.92f, 0.65f), col, 4f, ImDrawFlags.None, th);
                dl.AddRect(P(-0.58f, -0.96f), P(-0.14f, 0.82f), col, 2f, ImDrawFlags.None, th);
                dl.AddRect(P(0.14f, -0.96f), P(0.58f, 0.82f), col, 2f, ImDrawFlags.None, th);
                // Spinal siege lance glow down the center
                dl.AddRectFilled(P(-0.07f, -0.98f), P(0.07f, 0.35f), engine);
                dl.AddRectFilled(P(-0.22f, 0.20f), P(0.22f, 0.48f), cockpit, 2f);
                dl.AddRectFilled(P(-0.74f, 0.65f), P(-0.56f, 0.92f), engine);
                dl.AddRectFilled(P(-0.42f, 0.82f), P(-0.22f, 0.96f), engine);
                dl.AddRectFilled(P(0.22f, 0.82f), P(0.42f, 0.96f), engine);
                dl.AddRectFilled(P(0.56f, 0.65f), P(0.74f, 0.92f), engine);
                break;

            default:
                dl.AddTriangleFilled(P(0f, -0.92f), P(0.82f, 0.72f), P(-0.82f, 0.72f), hullFill);
                dl.AddTriangle(P(0f, -0.92f), P(0.82f, 0.72f), P(-0.82f, 0.72f), col, th);
                dl.AddCircleFilled(P(0f, -0.15f), r * 0.16f, cockpit);
                break;
        }
    }

    private void DrawArcadeShipyardTab(GameState s, float scale)
    {
        ImGui.BeginChild("##ShipyardList");
        var dl = ImGui.GetWindowDrawList();
        foreach (var ship in GameCatalog.Ships)
        {
            bool owned = s.OwnedShipIds.Contains(ship.Id);
            bool active = s.ActiveShipId == ship.Id;
            var pMin = ImGui.GetCursorScreenPos();
            float cardW = ImGui.GetContentRegionAvail().X;
            var accent = active ? new Vector4(0.20f, 0.90f, 0.48f, 1f) : owned ? new Vector4(0.22f, 0.74f, 0.97f, 1f) : new Vector4(0.000f, 0.471f, 0.831f, 1f);

            ImGui.BeginGroup();
            ImGui.Dummy(new Vector2(cardW, 6f * scale));
            ImGui.Indent(64f * scale);
            UiTextColored(accent, $"{ship.Name.ToUpperInvariant()}  [{ship.ClassLabel}]  {(active ? "★ ACTIVE" : owned ? "OWNED" : "")}");
            UiTextWrapped(ship.Description);
            UiTextDisabled($"Shield {ship.MaxShield:N0} | Armor {ship.MaxArmor:N0} | Hold {ship.OreHoldM3:N0} m3 | Warp {ship.WarpSpeedAu:0.1} AU/s | Slots H:{ship.HighSlots} M:{ship.MidSlots} L:{ship.LowSlots} | Drones: {ship.DroneBandwidth}");
            if (!owned && ship.MineralBuildCost.Count > 0)
            {
                long minVal = ship.MineralBuildValue();
                bool canBuild = ship.MineralBuildCost.All(kv => s.HangarMinerals.GetValueOrDefault(kv.Key, 0) >= kv.Value);
                UiTextColored(canBuild ? new Vector4(0.20f, 0.88f, 0.48f, 1f) : new Vector4(0.22f, 0.74f, 0.97f, 1f),
                    $"Blueprint Minerals (Worth {GameEngine.FormatCr(minVal)} vs {GameEngine.FormatCr(ship.Price)} Buy){(canBuild ? " [READY TO BUILD]" : "")}:");
                int mIdx = 0;
                foreach (var kv in ship.MineralBuildCost)
                {
                    int have = s.HangarMinerals.GetValueOrDefault(kv.Key, 0);
                    if (mIdx % 4 != 0) { ImGui.SameLine(); UiTextDisabled(" | "); ImGui.SameLine(); }
                    UiTextColored(have >= kv.Value ? new Vector4(0.20f, 0.88f, 0.48f, 1f) : new Vector4(0.96f, 0.44f, 0.36f, 1f),
                        $"{ResourceCatalog.Mineral(kv.Key).DisplayName}: {have:N0}/{kv.Value:N0}");
                    mIdx++;
                }
            }
            if (owned && !active)
            {
                if (OrangeSmallButton($"BOARD SHIP##{ship.Id}")) { _engine.SwitchShip(ship.Id); }
            }
            else if (!owned)
            {
                if (OrangeSmallButton($"BUY ({GameEngine.FormatCr(ship.Price)})##{ship.Id}")) { _engine.BuyShip(ship.Id); }
                if (!owned && ship.MineralBuildCost.Count > 0)
                {
                    bool canBuild = ship.MineralBuildCost.All(kv => s.HangarMinerals.GetValueOrDefault(kv.Key, 0) >= kv.Value);
                    ImGui.SameLine();
                    if (canBuild)
                    {
                        if (OrangeSmallButton($"MANUFACTURE##{ship.Id}")) { _engine.ManufactureShip(ship.Id); }
                    }
                    else
                    {
                        if (ImGui.SmallButton($"MANUFACTURE##{ship.Id}")) { _engine.ManufactureShip(ship.Id); }
                    }
                }
            }
            ImGui.Unindent(64f * scale);
            ImGui.Dummy(new Vector2(cardW, 6f * scale));
            ImGui.EndGroup();

            var pMax = new Vector2(pMin.X + cardW, ImGui.GetItemRectMax().Y);
            dl.AddRect(pMin, pMax, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, 0.40f)), 8f * scale);
            dl.AddRectFilled(pMin, new Vector2(pMin.X + 4f * scale, pMax.Y), ImGui.ColorConvertFloat4ToU32(accent), 3f * scale);
            DrawShipIcon(dl, new Vector2(pMin.X + 34f * scale, (pMin.Y + pMax.Y) * 0.5f), 22f * scale, ship, ImGui.ColorConvertFloat4ToU32(accent), scale);
            ImGui.Spacing();
        }
        ImGui.EndChild();
    }

    private void DrawArcadeIndustryTab(GameState s, float scale)
    {
        int activeJobs = s.ManufacturingJobs.Count(j => !j.Completed);
        int doneJobs = s.ManufacturingJobs.Count(j => j.Completed);
        UiTextColored(new Vector4(0.22f, 0.74f, 0.97f, 1f), $"PRODUCTION LINES: {activeJobs}/{s.MaxManufacturingSlots()}   |   COMPLETED: {doneJobs}");
        if (doneJobs > 0)
        {
            ImGui.SameLine();
            if (OrangeSmallButton("COLLECT ALL COMPLETED")) { _engine.CollectAllCompletedManufacturingJobs(); }
        }
        ImGui.Separator();
        ImGui.BeginChild("##IndustryList");
        var dl = ImGui.GetWindowDrawList();
        foreach (var rec in ResourceCatalog.Recipes)
        {
            long payout = (long)(rec.BaseSellPrice * s.ManufacturingValueMultiplier());
            var pMin = ImGui.GetCursorScreenPos();
            float cardW = ImGui.GetContentRegionAvail().X;

            ImGui.BeginGroup();
            ImGui.Dummy(new Vector2(cardW, 5f * scale));
            ImGui.Indent(14f * scale);
            string outLabel = !string.IsNullOrEmpty(rec.OutputModuleId) && GameCatalog.ModuleById.TryGetValue(rec.OutputModuleId, out var outMod)
                ? $"Outputs: {outMod.Name} (Vault • Value {GameEngine.FormatCr(outMod.Price)})"
                : $"Payout: {GameEngine.FormatCr(payout)}";
            UiTextColored(new Vector4(0.169f, 0.584f, 0.910f, 1f), $"[T{rec.Tier}] {rec.Name}   ->   {outLabel}");
            UiTextDisabled(rec.Description);
            string mats = string.Join(", ", rec.MineralCosts.Select(kv => $"{ResourceCatalog.Mineral(kv.Key).DisplayName} x{kv.Value:N0}"));
            UiTextDisabled($"Requires: {mats}");
            if (OrangeSmallButton($"START JOB ({GameEngine.FormatDuration((long)(rec.BaseDurationSeconds * s.ManufacturingTimeMultiplier()))})##{rec.Id}"))
                _engine.StartManufacturingJob(rec.Id);
            ImGui.Unindent(14f * scale);
            ImGui.Dummy(new Vector2(cardW, 5f * scale));
            ImGui.EndGroup();

            var pMax = new Vector2(pMin.X + cardW, ImGui.GetItemRectMax().Y);
            dl.AddRect(pMin, pMax, ImGui.ColorConvertFloat4ToU32(new Vector4(0.22f, 0.74f, 0.97f, 0.35f)), 7f * scale);
            dl.AddRectFilled(pMin, new Vector2(pMin.X + 4f * scale, pMax.Y), ImGui.ColorConvertFloat4ToU32(new Vector4(0.000f, 0.471f, 0.831f, 1f)), 3f * scale);
            ImGui.Spacing();
        }
        ImGui.EndChild();
    }

    private void DrawContractsOverlay(GameState s, int width, int height, float scale)
    {
        BeginCenteredModal("AGENT CONTRACTS BOARD", width, height, 0.76f, 0.80f);
        if (ImGui.Button("CLOSE")) _engine.SetOverlay(ActiveOverlay.None);
        ImGui.Separator();
        DrawArcadeContractsTab(s, scale);
        ImGui.End();
    }

    private void DrawArcadeContractsTab(GameState s, float scale)
    {
        double streakMult = s.ContractStreakMultiplier;
        int streakPct = (int)Math.Round((streakMult - 1.0) * 100.0);
        UiTextColored(new Vector4(0.22f, 0.74f, 0.97f, 1f),
            $"RANK: {s.AgentRankTitle.ToUpperInvariant()}   |   STANDING: {s.AgentStanding:0.00}   |   COMPLETED: {s.CompletedContractsCount}");
        ImGui.SameLine();
        UiTextColored(new Vector4(0.169f, 0.584f, 0.910f, 1f),
            $"   |   STREAK: {s.ContractStreak} (+{streakPct}% Cr)");
        ImGui.SameLine();
        int openContractCount = s.Contracts.Count(c => !c.Accepted);
        if (openContractCount > 0)
        {
            if (OrangeSmallButton($"ACCEPT ALL ({openContractCount})##accept_all_contracts")) { _engine.AcceptAllContracts(); }
            ImGui.SameLine();
        }
        if (ImGui.SmallButton("REFRESH OPEN BOARD")) { _engine.RefreshContractBoard(); }
        UiTextColored(new Vector4(0.65f, 0.68f, 0.74f, 1f),
            "Accept & claim contracts anytime from the sidebar. Higher standing & streaks unlock Tier II/III payouts, bonus minerals, and skill training boosts.");
        ImGui.Separator();
        ImGui.BeginChild("##ContractsList");
        var dl = ImGui.GetWindowDrawList();
        var ordered = s.Contracts
            .OrderByDescending(c => c.Accepted && c.Completed)
            .ThenByDescending(c => c.Accepted)
            .ThenByDescending(c => c.Tier)
            .ToList();
        foreach (var c in ordered)
        {
            var pMin = ImGui.GetCursorScreenPos();
            float cardW = ImGui.GetContentRegionAvail().X;
            var accent = c.Completed
                ? new Vector4(0.20f, 0.90f, 0.48f, 1f)
                : c.Tier >= 3
                    ? new Vector4(0.98f, 0.74f, 0.22f, 1f)
                    : c.Tier == 2
                        ? new Vector4(0.76f, 0.52f, 1.0f, 1f)
                        : new Vector4(0.22f, 0.74f, 0.97f, 1f);
            string tierTag = c.Tier >= 3 ? "TIER III ELITE" : (c.Tier == 2 ? "TIER II PRIORITY" : "TIER I STANDARD");
            long effectiveCr = (long)(c.RewardCr * s.IncomeMultiplier * streakMult);

            ImGui.BeginGroup();
            ImGui.Dummy(new Vector2(cardW, 5f * scale));
            ImGui.Indent(14f * scale);
            UiTextColored(accent, $"[{tierTag}]  {c.Title}  ({c.Type})");
            UiTextWrapped(c.Description);

            string bonusText = $"Reward: {GameEngine.FormatCr(effectiveCr)}";
            if (c.BonusMineral.HasValue && c.BonusMineralQty > 0)
                bonusText += $"   +   {c.BonusMineralQty:N0} {ResourceCatalog.Mineral(c.BonusMineral.Value).DisplayName}";
            if (c.SkillBoostSeconds > 0)
                bonusText += $"   +   -{c.SkillBoostSeconds}s Skill Time";
            bonusText += $"   +   {c.StandingGain:0.00} Standing";
            UiTextColored(new Vector4(0.169f, 0.584f, 0.910f, 1f), bonusText);

            if (c.Accepted)
            {
                float pct = Math.Clamp(c.CurrentAmount / (float)Math.Max(1, c.TargetAmount), 0f, 1f);
                string progLabel = c.Type == ContractType.MarketDelivery
                    ? $"{c.CurrentAmount:N0}k / {c.TargetAmount:N0}k Cr"
                    : $"{c.CurrentAmount:N0} / {c.TargetAmount:N0}";
                ImGui.ProgressBar(pct, new Vector2(300f * scale, 16f * scale), progLabel);
                ImGui.SameLine();
                if (c.Completed)
                {
                    if (OrangeSmallButton($"CLAIM REWARD##{c.Id}")) { _engine.ClaimContractReward(c.Id); }
                }
                else
                {
                    if (ImGui.SmallButton($"ABANDON##{c.Id}")) { _engine.AbandonContract(c.Id); }
                }
            }
            else
            {
                if (OrangeSmallButton($"ACCEPT CONTRACT##{c.Id}")) { _engine.AcceptContract(c.Id); }
            }
            ImGui.Unindent(14f * scale);
            ImGui.Dummy(new Vector2(cardW, 5f * scale));
            ImGui.EndGroup();

            var pMax = new Vector2(pMin.X + cardW, ImGui.GetItemRectMax().Y);
            dl.AddRect(pMin, pMax, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, 0.42f)), 7f * scale);
            dl.AddRectFilled(pMin, new Vector2(pMin.X + 4f * scale, pMax.Y), ImGui.ColorConvertFloat4ToU32(accent), 3f * scale);
            ImGui.Spacing();
        }
        ImGui.EndChild();
    }

    private void DrawHangarPlacesSubTab(GameState s, float scale)
    {
        if (string.IsNullOrWhiteSpace(_placesTransferDestSystemId) || !GalaxyMap.SystemById.ContainsKey(_placesTransferDestSystemId))
            _placesTransferDestSystemId = s.CurrentSystemId;

        var destSys = GalaxyMap.SystemById[_placesTransferDestSystemId];
        var dl = ImGui.GetWindowDrawList();

        // 1. Active Freighter Haul Status Banner
        if (s.ActiveFreighterHaul != null)
        {
            var job = s.ActiveFreighterHaul;
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            long totalMs = Math.Max(1L, job.EndsAtMs - job.StartedAtMs);
            long remMs = Math.Max(0L, job.EndsAtMs - now);
            float frac = Math.Clamp((float)(now - job.StartedAtMs) / totalMs, 0f, 1f);
            string toName = GalaxyMap.SystemById.TryGetValue(job.ToSystemId, out var ts) ? (ts.StationName ?? ts.Name) : job.ToSystemId;

            var bMin = ImGui.GetCursorScreenPos();
            float bW = ImGui.GetContentRegionAvail().X;
            ImGui.BeginGroup();
            ImGui.Dummy(new Vector2(bW, 4f * scale));
            ImGui.Indent(12f * scale);
            UiTextColored(new Vector4(0.22f, 0.74f, 0.97f, 1f), $"TITAN FREIGHTER IN TRANSIT  •  {job.FromLabel} -> {toName}  ({job.Hops}j • FREE)");
            UiTextDisabled($"Hauling {job.Cargo.TotalUnits():N0} units  |  ETA: {GameEngine.FormatDuration((remMs + 999L) / 1000L)}");
            ImGui.PushStyleColor(ImGuiCol.PlotHistogram, new Vector4(0.22f, 0.74f, 0.97f, 1f));
            ImGui.ProgressBar(frac, new Vector2(Math.Max(120f * scale, bW - 24f * scale), 10f * scale), "");
            ImGui.PopStyleColor();
            ImGui.Unindent(12f * scale);
            ImGui.Dummy(new Vector2(bW, 4f * scale));
            ImGui.EndGroup();
            var bMax = new Vector2(bMin.X + bW, ImGui.GetItemRectMax().Y);
            dl.AddRect(bMin, bMax, ImGui.ColorConvertFloat4ToU32(new Vector4(0.22f, 0.74f, 0.97f, 0.55f)), 7f * scale);
            dl.AddRectFilled(bMin, new Vector2(bMin.X + 4f * scale, bMax.Y), ImGui.ColorConvertFloat4ToU32(new Vector4(0.22f, 0.74f, 0.97f, 1f)), 3f * scale);
            ImGui.Spacing();
        }

        // Gather all non-empty stations
        var stationEntries = new List<(StarSystemDef Sys, StationHangarStorage Hangar)>();
        foreach (var sys in GalaxyMap.Systems)
        {
            StationHangarStorage? h;
            if (sys.Id == s.CurrentSystemId)
            {
                h = new StationHangarStorage
                {
                    Ores = s.HangarOres,
                    Minerals = s.HangarMinerals,
                    MoonOres = s.HangarMoonOres,
                    Loot = s.HangarLoot
                };
            }
            else
            {
                s.StationHangars.TryGetValue(sys.Id, out h);
            }
            if (h != null && !h.IsEmpty())
                stationEntries.Add((sys, h));
        }

        if (_placesFilterSystemId != null && !stationEntries.Any(e => e.Sys.Id == _placesFilterSystemId))
            _placesFilterSystemId = null;

        // Build flat list of all items across all stations (for pruning stale selections + display)
        var allItems = new List<(StationItemKey Key, StarSystemDef Sys, string Name, string CatTag, Vector4 CatColor, int Qty, long BaseVal, long MarketVal)>();
        foreach (var (sys, h) in stationEntries)
        {
            foreach (var kv in h.Ores.Where(kv => kv.Value > 0))
            {
                var info = ResourceCatalog.Ore(kv.Key);
                allItems.Add((new StationItemKey(sys.Id, StationItemCategory.Ore, (int)kv.Key), sys, info.DisplayName, "ORE", new Vector4(0.95f, 0.65f, 0.20f, 1f), kv.Value, info.BasePrice * kv.Value, _engine.EstimateStationItemSellValue(s, sys.Id, StationItemCategory.Ore, (int)kv.Key, kv.Value)));
            }
            foreach (var kv in h.Minerals.Where(kv => kv.Value > 0))
            {
                var info = ResourceCatalog.Mineral(kv.Key);
                allItems.Add((new StationItemKey(sys.Id, StationItemCategory.Mineral, (int)kv.Key), sys, info.DisplayName, "MINERAL", new Vector4(0.22f, 0.74f, 0.97f, 1f), kv.Value, info.BasePrice * kv.Value, _engine.EstimateStationItemSellValue(s, sys.Id, StationItemCategory.Mineral, (int)kv.Key, kv.Value)));
            }
            foreach (var kv in h.MoonOres.Where(kv => kv.Value > 0))
            {
                var info = ResourceCatalog.MoonOre(kv.Key);
                allItems.Add((new StationItemKey(sys.Id, StationItemCategory.MoonOre, (int)kv.Key), sys, info.DisplayName, "MOON", new Vector4(0.75f, 0.52f, 1.0f, 1f), kv.Value, info.BasePrice * kv.Value, _engine.EstimateStationItemSellValue(s, sys.Id, StationItemCategory.MoonOre, (int)kv.Key, kv.Value)));
            }
            foreach (var kv in h.Loot.Where(kv => kv.Value > 0))
            {
                var info = ResourceCatalog.Loot(kv.Key);
                allItems.Add((new StationItemKey(sys.Id, StationItemCategory.Loot, (int)kv.Key), sys, info.DisplayName, "LOOT", new Vector4(0.20f, 0.90f, 0.48f, 1f), kv.Value, info.BasePrice * kv.Value, _engine.EstimateStationItemSellValue(s, sys.Id, StationItemCategory.Loot, (int)kv.Key, kv.Value)));
            }
        }

        // Prune stale selections
        var validKeys = new HashSet<StationItemKey>(allItems.Select(x => x.Key));
        _placesSelectedItems.RemoveWhere(k => !validKeys.Contains(k));

        // 2. Station Filter Strip (ALL STATIONS + each station with items)
        UiTextColored(new Vector4(0.169f, 0.584f, 0.910f, 1f), "STATION INVENTORY & LOGISTICS");
        ImGui.SameLine(0f, 10f * scale);
        UiTextDisabled("Courier cost scales with jump distance (4% + 2%/jump). Own a Titan Freighter for FREE automated hauling!");

        long totalAllVal = stationEntries.Sum(e => e.Hangar.EstimateValue());
        if (ArcadeToggleButton($"ALL STATIONS ({stationEntries.Count}) • {GameEngine.FormatCr(totalAllVal)}##flt_all", _placesFilterSystemId == null, new Vector4(0.22f, 0.74f, 0.97f, 1f), new Vector2(0f, 26f * scale)))
            _placesFilterSystemId = null;

        float availW = ImGui.GetContentRegionAvail().X;
        foreach (var (sys, h) in stationEntries)
        {
            ImGui.SameLine(0f, 6f * scale);
            if (ImGui.GetContentRegionAvail().X < 150f * scale)
                ImGui.NewLine();
            bool isCur = sys.Id == s.CurrentSystemId;
            int hopsFromHere = GalaxyMap.GetJumpDistance(s.CurrentSystemId, sys.Id);
            string tag = isCur ? "[HERE]" : $"{hopsFromHere}j";
            var chipColor = isCur ? new Vector4(0.20f, 0.90f, 0.48f, 1f) : new Vector4(0.95f, 0.50f, 0.13f, 1f);
            if (ArcadeToggleButton($"{sys.Name} {tag} ({GameEngine.FormatCr(h.EstimateValue())})##flt_{sys.Id}", _placesFilterSystemId == sys.Id, chipColor, new Vector2(0f, 26f * scale)))
                _placesFilterSystemId = sys.Id;
        }
        ImGui.Separator();

        // Filtered visible items
        var visibleItems = _placesFilterSystemId == null
            ? allItems
            : allItems.Where(x => x.Sys.Id == _placesFilterSystemId).ToList();

        // 3. Selection & Destination Action Bar
        if (ImGui.SmallButton($"SELECT ALL ({visibleItems.Count})##pl_selall"))
        {
            foreach (var it in visibleItems) _placesSelectedItems.Add(it.Key);
        }
        ImGui.SameLine(0f, 6f * scale);
        if (ImGui.SmallButton($"CLEAR ({_placesSelectedItems.Count})##pl_clear"))
        {
            _placesSelectedItems.Clear();
        }
        ImGui.SameLine(0f, 14f * scale);
        ImGui.TextUnformatted("Move To:");
        ImGui.SameLine(0f, 6f * scale);
        ImGui.SetNextItemWidth(260f * scale);
        if (ImGui.BeginCombo("##placesDest", $"{destSys.Name} — {destSys.StationName ?? destSys.Name}"))
        {
            foreach (var sys in GalaxyMap.Systems)
            {
                bool sel = sys.Id == _placesTransferDestSystemId;
                int j = GalaxyMap.GetJumpDistance(s.CurrentSystemId, sys.Id);
                string jLabel = sys.Id == s.CurrentSystemId ? "[HERE]" : $"{j}j";
                if (ImGui.Selectable($"{sys.Name} {jLabel} — {sys.StationName ?? sys.Name}##dst_{sys.Id}", sel))
                    _placesTransferDestSystemId = sys.Id;
                if (sel) ImGui.SetItemDefaultFocus();
            }
            ImGui.EndCombo();
        }

        // Compute selected stats
        var selectedRows = allItems.Where(x => _placesSelectedItems.Contains(x.Key)).ToList();
        var movableRows = selectedRows.Where(x => x.Sys.Id != _placesTransferDestSystemId).ToList();
        long selectedSellTotal = selectedRows.Sum(x => x.MarketVal);
        long selectedMoveFee = 0L;
        int selectedMoveHops = 0;
        foreach (var grp in movableRows.GroupBy(x => x.Sys.Id))
        {
            int hops = GalaxyMap.GetJumpDistance(grp.Key, _placesTransferDestSystemId);
            selectedMoveHops += hops;
            selectedMoveFee += GameEngine.CalculateTransferFee(grp.Sum(x => x.BaseVal), hops);
        }

        bool ownsFreighter = GameEngine.OwnsFreighter(s);
        bool canFreighter = GameEngine.CanDispatchFreighter(s, out string freighterReason);
        long freighterDurSec = GameEngine.GetFreighterHaulDurationMs(selectedMoveHops) / 1000L;

        // Action Buttons Row
        ImGui.Spacing();
        bool hasMovable = movableRows.Count > 0;
        if (!hasMovable) ImGui.BeginDisabled();
        if (OrangeSmallButton(hasMovable
            ? $"COURIER MOVE {movableRows.Count} ({selectedMoveHops}j • {GameEngine.FormatCr(selectedMoveFee)})##pl_mv_courier"
            : "COURIER MOVE (SELECT ITEMS)##pl_mv_courier"))
        {
            _engine.TransferSelectedItems(movableRows.Select(x => x.Key), _placesTransferDestSystemId, useFreighter: false);
            foreach (var r in movableRows) _placesSelectedItems.Remove(r.Key);
        }
        if (!hasMovable) ImGui.EndDisabled();

        ImGui.SameLine(0f, 8f * scale);
        if (ownsFreighter)
        {
            bool enableFreighter = hasMovable && canFreighter;
            if (!enableFreighter) ImGui.BeginDisabled();
            string fLabel = hasMovable
                ? $"FREIGHTER HAUL (FREE • {GameEngine.FormatDuration(freighterDurSec)})##pl_mv_freighter"
                : "FREIGHTER HAUL (FREE)##pl_mv_freighter";
            if (ArcadeToggleButton(fLabel, enableFreighter, new Vector4(0.22f, 0.74f, 0.97f, 1f), new Vector2(0f, 22f * scale)))
            {
                _engine.TransferSelectedItems(movableRows.Select(x => x.Key), _placesTransferDestSystemId, useFreighter: true);
                foreach (var r in movableRows) _placesSelectedItems.Remove(r.Key);
            }
            if (!enableFreighter)
            {
                ImGui.EndDisabled();
                if (!canFreighter && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    ImGui.SetTooltip(freighterReason);
            }
        }
        else
        {
            ImGui.BeginDisabled();
            ImGui.SmallButton("FREIGHTER HAUL (OWN FREIGHTER FOR FREE)##pl_mv_nofreighter");
            ImGui.EndDisabled();
        }

        ImGui.SameLine(0f, 8f * scale);
        bool hasSelected = selectedRows.Count > 0;
        if (!hasSelected) ImGui.BeginDisabled();
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.10f, 0.55f, 0.28f, 1f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.13f, 0.72f, 0.36f, 1f));
        if (ImGui.SmallButton(hasSelected
            ? $"SELL SELECTED (+{GameEngine.FormatCr(selectedSellTotal)})##pl_sell_sel"
            : "SELL SELECTED##pl_sell_sel"))
        {
            _engine.SellSelectedStationItems(selectedRows.Select(x => x.Key));
            foreach (var r in selectedRows) _placesSelectedItems.Remove(r.Key);
        }
        ImGui.PopStyleColor(2);
        if (!hasSelected) ImGui.EndDisabled();

        ImGui.Separator();

        // 4. Item List
        ImGui.BeginChild("##PlacesListScroll");
        if (visibleItems.Count == 0)
        {
            UiTextDisabled("No items stored here. Mine ore or loot wrecks and dock to store assets!");
        }
        else
        {
            foreach (var item in visibleItems)
            {
                bool isChecked = _placesSelectedItems.Contains(item.Key);
                if (ImGui.Checkbox($"##chk_{item.Key.SystemId}_{(int)item.Key.Category}_{item.Key.EnumId}", ref isChecked))
                {
                    if (isChecked) _placesSelectedItems.Add(item.Key);
                    else _placesSelectedItems.Remove(item.Key);
                }
                ImGui.SameLine(0f, 8f * scale);
                UiTextColored(item.CatColor, $"[{item.CatTag}]");
                ImGui.SameLine(0f, 6f * scale);
                ImGui.TextUnformatted($"{item.Name}  x{item.Qty:N0}");

                ImGui.SameLine(0f, 12f * scale);
                bool isHere = item.Sys.Id == s.CurrentSystemId;
                int hopsToDest = GalaxyMap.GetJumpDistance(item.Sys.Id, _placesTransferDestSystemId);
                string locStr = isHere
                    ? $"@ {item.Sys.Name} [HERE]"
                    : $"@ {item.Sys.Name}";
                if (hopsToDest > 0)
                    locStr += $" ({hopsToDest}j to {destSys.Name})";
                else
                    locStr += " (at dest)";
                UiTextDisabled(locStr);

                float rightX = ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X;
                string sellLabel = $"SELL (+{GameEngine.FormatCr(item.MarketVal)})##qsell_{item.Key.SystemId}_{(int)item.Key.Category}_{item.Key.EnumId}";
                float btnW = ImGui.CalcTextSize($"SELL (+{GameEngine.FormatCr(item.MarketVal)})").X + 16f * scale;
                ImGui.SameLine(Math.Max(ImGui.GetCursorPosX() + 8f * scale, rightX - btnW));
                if (ImGui.SmallButton(sellLabel))
                {
                    _engine.SellStationItem(item.Key.SystemId, item.Key.Category, item.Key.EnumId, item.Qty);
                    _placesSelectedItems.Remove(item.Key);
                }
            }
        }
        ImGui.EndChild();
    }

    private void DrawHangarAndMarketTab(GameState s, float scale)
    {
        int placesWithAssets = s.StationHangars.Count(kv => !kv.Value.IsEmpty());
        bool currentHasItems = s.HangarOres.Values.Any(v => v > 0) || s.HangarMinerals.Values.Any(v => v > 0) || s.HangarMoonOres.Values.Any(v => v > 0) || s.HangarLoot.Values.Any(v => v > 0);
        if (currentHasItems && (!s.StationHangars.TryGetValue(s.CurrentSystemId, out var ch) || ch.IsEmpty()))
            placesWithAssets++;

        float subW = 190f * scale;
        if (ArcadeToggleButton("LOCAL HANGAR", _hangarSubTab == 0, new Vector4(0.000f, 0.471f, 0.831f, 1f), new Vector2(subW, 28f * scale)))
            _hangarSubTab = 0;
        ImGui.SameLine(0f, 8f * scale);
        if (ArcadeToggleButton($"PLACES ({placesWithAssets} STATIONS)", _hangarSubTab == 1, new Vector4(0.22f, 0.74f, 0.97f, 1f), new Vector2(subW, 28f * scale)))
            _hangarSubTab = 1;
        ImGui.SameLine(0f, 12f * scale);
        UiTextDisabled("Ship building & manufacturing use minerals stored in THIS Starport's hangar.");
        ImGui.Separator();

        if (_hangarSubTab == 1)
        {
            DrawHangarPlacesSubTab(s, scale);
            return;
        }

        double mult = s.CurrentSystem.MarketPriceMultiplier;
        long totalOreCr = s.HangarOres.Where(kv => kv.Value > 0)
            .Sum(kv => GameEngine.CalculateSellPayout(ResourceCatalog.Ore(kv.Key).BasePrice, kv.Value, mult));
        long totalMoonCr = s.HangarMoonOres.Where(kv => kv.Value > 0)
            .Sum(kv => GameEngine.CalculateSellPayout(ResourceCatalog.MoonOre(kv.Key).BasePrice, kv.Value, mult));
        long totalLootCr = s.HangarLoot.Where(kv => kv.Value > 0)
            .Sum(kv => GameEngine.CalculateSellPayout(ResourceCatalog.Loot(kv.Key).BasePrice, kv.Value, mult));
        long totalMinCr = s.HangarMinerals.Where(kv => kv.Value > 0)
            .Sum(kv => GameEngine.CalculateSellPayout(ResourceCatalog.Mineral(kv.Key).BasePrice, kv.Value, mult));
        long totalAllCr = totalOreCr + totalMoonCr + totalLootCr + totalMinCr;

        if (OrangeButton("REFINE ALL ORES")) { _engine.RefineAllOres(); }
        ImGui.SameLine();
        if (ImGui.Button($"SELL ALL HANGAR ({GameEngine.FormatCr(totalAllCr)})"))
        {
            _engine.SellAllHangarItems();
        }
        if (s.ActiveShip.ShipClass == ShipClass.Hauler)
        {
            ImGui.SameLine();
            if (OrangeButton("LOAD ALL INTO FREIGHTER"))
            {
                _engine.LoadAllHangarIntoFreighter();
            }
        }
        long remoteVal = _engine.GetOtherStationsAssetValue();
        if (remoteVal > 0)
        {
            long fee = Math.Max(1_000L, (long)Math.Ceiling(remoteVal * 0.10));
            ImGui.SameLine();
            if (ImGui.Button($"TRANSFER ALL REMOTE ASSETS (10%: {GameEngine.FormatCr(fee)})"))
            {
                _engine.TransferAllAssetsToCurrentStation();
            }
        }
        ImGui.SameLine();
        UiTextDisabled("Sell 1 unit, partial stacks, a single stack, custom qty, or by category.");
        ImGui.Separator();

        ImGui.Columns(2, "##HangarCols", true);

        // ---- LEFT COLUMN: RAW ORES, MOON ORES, SALVAGE & LOOT ----
        ImGui.BeginChild("##HangarLeftScroll", Vector2.Zero, ImGuiChildFlags.None);

        var activeOres = ResourceCatalog.Ores
            .Select(o => (Info: o, Qty: s.HangarOres.GetValueOrDefault(o.Type, 0)))
            .Where(x => x.Qty > 0)
            .ToList();
        var activeMoons = ResourceCatalog.MoonOres
            .Select(m => (Info: m, Qty: s.HangarMoonOres.GetValueOrDefault(m.Type, 0)))
            .Where(x => x.Qty > 0)
            .ToList();
        var activeLoot = ResourceCatalog.LootItems
            .Select(l => (Info: l, Qty: s.HangarLoot.GetValueOrDefault(l.Type, 0)))
            .Where(x => x.Qty > 0)
            .ToList();

        // Raw Ores
        UiTextColored(new Vector4(0.000f, 0.471f, 0.831f, 1f), "RAW ORES");
        if (activeOres.Count > 0)
        {
            ImGui.SameLine();
            if (ImGui.SmallButton($"Sell All Ores ({GameEngine.FormatCr(totalOreCr)})##sell_all_ores"))
            {
                _engine.SellAllHangarOres();
            }
            foreach (var item in activeOres)
            {
                DrawHangarSellRow(
                    rowId: $"ore_{item.Info.Type}",
                    name: item.Info.DisplayName,
                    colorHex: item.Info.ColorHex,
                    qty: item.Qty,
                    basePrice: item.Info.BasePrice,
                    mult: mult,
                    category: HangarSellCategory.Ore,
                    enumId: (int)item.Info.Type,
                    onSell: q => _engine.SellHangarOre(item.Info.Type, q),
                    scale: scale);
            }
        }
        else
        {
            UiTextDisabled("  No raw ores in hangar.");
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        // Moon Ores
        UiTextColored(new Vector4(0.68f, 0.78f, 0.96f, 1f), "MOON ORES");
        if (activeMoons.Count > 0)
        {
            ImGui.SameLine();
            if (ImGui.SmallButton($"Sell All Moons ({GameEngine.FormatCr(totalMoonCr)})##sell_all_moons"))
            {
                _engine.SellAllHangarMoonOres();
            }
            foreach (var item in activeMoons)
            {
                DrawHangarSellRow(
                    rowId: $"moon_{item.Info.Type}",
                    name: item.Info.DisplayName,
                    colorHex: item.Info.ColorHex,
                    qty: item.Qty,
                    basePrice: item.Info.BasePrice,
                    mult: mult,
                    category: HangarSellCategory.MoonOre,
                    enumId: (int)item.Info.Type,
                    onSell: q => _engine.SellHangarMoonOre(item.Info.Type, q),
                    scale: scale);
            }
        }
        else
        {
            UiTextDisabled("  No moon ores in hangar.");
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        // Salvage & Loot
        UiTextColored(new Vector4(0.76f, 0.52f, 1.0f, 1f), "SALVAGE & LOOT");
        if (activeLoot.Count > 0)
        {
            ImGui.SameLine();
            if (ImGui.SmallButton($"Sell All Loot ({GameEngine.FormatCr(totalLootCr)})##sell_all_loot"))
            {
                _engine.SellAllHangarLoot();
            }
            foreach (var item in activeLoot)
            {
                DrawHangarSellRow(
                    rowId: $"loot_{item.Info.Type}",
                    name: item.Info.DisplayName,
                    colorHex: item.Info.ColorHex,
                    qty: item.Qty,
                    basePrice: item.Info.BasePrice,
                    mult: mult,
                    category: HangarSellCategory.Loot,
                    enumId: (int)item.Info.Type,
                    onSell: q => _engine.SellHangarLoot(item.Info.Type, q),
                    scale: scale);
            }
        }
        else
        {
            UiTextDisabled("  No salvage or relic loot in hangar.");
        }

        ImGui.EndChild();

        // ---- RIGHT COLUMN: REFINED MINERALS ----
        ImGui.NextColumn();
        ImGui.BeginChild("##HangarRightScroll", Vector2.Zero, ImGuiChildFlags.None);

        var activeMinerals = ResourceCatalog.Minerals
            .Select(m => (Info: m, Qty: s.HangarMinerals.GetValueOrDefault(m.Type, 0)))
            .Where(x => x.Qty > 0)
            .ToList();

        UiTextColored(new Vector4(0.22f, 0.74f, 0.97f, 1f), "REFINED MINERALS");
        if (activeMinerals.Count > 0)
        {
            ImGui.SameLine();
            if (ImGui.SmallButton($"Sell All Minerals ({GameEngine.FormatCr(totalMinCr)})##sell_all_minerals"))
            {
                _engine.SellAllHangarMinerals();
            }
            foreach (var item in activeMinerals)
            {
                DrawHangarSellRow(
                    rowId: $"min_{item.Info.Type}",
                    name: item.Info.DisplayName,
                    colorHex: item.Info.ColorHex,
                    qty: item.Qty,
                    basePrice: item.Info.BasePrice,
                    mult: mult,
                    category: HangarSellCategory.Mineral,
                    enumId: (int)item.Info.Type,
                    onSell: q => _engine.SellHangarMineral(item.Info.Type, q),
                    scale: scale);
            }
        }
        else
        {
            UiTextDisabled("  No refined minerals in hangar.");
            UiTextDisabled("  Refine raw ores to produce minerals for manufacturing.");
        }

        ImGui.EndChild();
        ImGui.Columns(1);

        DrawCustomSellPopup(s, scale);
    }

    private void DrawHangarSellRow(
        string rowId,
        string name,
        uint colorHex,
        int qty,
        long basePrice,
        double mult,
        HangarSellCategory category,
        int enumId,
        Action<int> onSell,
        float scale)
    {
        long unitCr = GameEngine.CalculateSellPayout(basePrice, 1, mult);
        long stackCr = GameEngine.CalculateSellPayout(basePrice, qty, mult);

        ImGui.Bullet();
        ImGui.SameLine();
        UiTextColored(HexToVec4(colorHex), name);
        ImGui.SameLine();
        UiText($"x{qty:N0}");
        ImGui.SameLine();
        UiTextDisabled($"({GameEngine.FormatCr(unitCr)} ea  |  Stack: {GameEngine.FormatCr(stackCr)})");

        ImGui.Indent(16f * scale);
        if (qty == 1)
        {
            if (OrangeSmallButton($"Sell 1 ({GameEngine.FormatCr(unitCr)})##s1_{rowId}"))
            {
                onSell(1);
            }
        }
        else
        {
            if (ImGui.SmallButton($"Sell 1##s1_{rowId}"))
            {
                onSell(1);
            }
            if (ImGui.IsItemHovered())
                UiTooltip($"Sell 1 {name} for {GameEngine.FormatCr(unitCr)}");

            if (qty >= 10)
            {
                ImGui.SameLine();
                long cr10 = GameEngine.CalculateSellPayout(basePrice, 10, mult);
                if (ImGui.SmallButton($"x10##s10_{rowId}"))
                {
                    onSell(10);
                }
                if (ImGui.IsItemHovered())
                    UiTooltip($"Sell 10 {name} for {GameEngine.FormatCr(cr10)}");
            }

            if (qty >= 100)
            {
                ImGui.SameLine();
                long cr100 = GameEngine.CalculateSellPayout(basePrice, 100, mult);
                if (ImGui.SmallButton($"x100##s100_{rowId}"))
                {
                    onSell(100);
                }
                if (ImGui.IsItemHovered())
                    UiTooltip($"Sell 100 {name} for {GameEngine.FormatCr(cr100)}");
            }

            int half = Math.Max(1, qty / 2);
            long halfCr = GameEngine.CalculateSellPayout(basePrice, half, mult);
            ImGui.SameLine();
            if (ImGui.SmallButton($"Half##shalf_{rowId}"))
            {
                onSell(half);
            }
            if (ImGui.IsItemHovered())
                UiTooltip($"Sell {half:N0} {name} (50%) for {GameEngine.FormatCr(halfCr)}");

            ImGui.SameLine();
            if (OrangeSmallButton($"Sell Stack##sall_{rowId}"))
            {
                onSell(qty);
            }
            if (ImGui.IsItemHovered())
                UiTooltip($"Sell entire stack ({qty:N0} {name}) for {GameEngine.FormatCr(stackCr)}");

            ImGui.SameLine();
            if (ImGui.SmallButton($"Qty...##scust_{rowId}"))
            {
                _customSellCategory = category;
                _customSellEnumId = enumId;
                _customSellName = name;
                _customSellBasePrice = basePrice;
                _customSellQty = Math.Clamp(qty / 2, 1, qty);
                _openCustomSellPopup = true;
            }
            if (ImGui.IsItemHovered())
                UiTooltip($"Choose a custom quantity of {name} to sell");
        }
        ImGui.Unindent(16f * scale);
        ImGui.Spacing();
    }

    private int GetAvailableCustomSellQty(GameState s) => _customSellCategory switch
    {
        HangarSellCategory.Ore => s.HangarOres.GetValueOrDefault((OreType)_customSellEnumId, 0),
        HangarSellCategory.MoonOre => s.HangarMoonOres.GetValueOrDefault((MoonOreType)_customSellEnumId, 0),
        HangarSellCategory.Loot => s.HangarLoot.GetValueOrDefault((LootItemType)_customSellEnumId, 0),
        HangarSellCategory.Mineral => s.HangarMinerals.GetValueOrDefault((MineralType)_customSellEnumId, 0),
        _ => 0
    };

    private void ExecuteCustomSell(int qty)
    {
        switch (_customSellCategory)
        {
            case HangarSellCategory.Ore:     _engine.SellHangarOre((OreType)_customSellEnumId, qty); break;
            case HangarSellCategory.MoonOre: _engine.SellHangarMoonOre((MoonOreType)_customSellEnumId, qty); break;
            case HangarSellCategory.Loot:    _engine.SellHangarLoot((LootItemType)_customSellEnumId, qty); break;
            case HangarSellCategory.Mineral: _engine.SellHangarMineral((MineralType)_customSellEnumId, qty); break;
        }
    }

    private void DrawCustomSellPopup(GameState s, float scale)
    {
        if (_openCustomSellPopup)
        {
            ImGui.OpenPopup("Sell Custom Quantity##CustomSellPopup");
            _openCustomSellPopup = false;
        }

        bool open = true;
        if (ImGui.BeginPopupModal("Sell Custom Quantity##CustomSellPopup", ref open, ImGuiWindowFlags.AlwaysAutoResize))
        {
            int available = GetAvailableCustomSellQty(s);
            if (available <= 0)
            {
                ImGui.CloseCurrentPopup();
                ImGui.EndPopup();
                return;
            }

            _customSellQty = Math.Clamp(_customSellQty, 1, available);
            double mult = s.CurrentSystem.MarketPriceMultiplier;
            long unitCr = GameEngine.CalculateSellPayout(_customSellBasePrice, 1, mult);
            long payoutCr = GameEngine.CalculateSellPayout(_customSellBasePrice, _customSellQty, mult);

            UiTextColored(new Vector4(0.169f, 0.584f, 0.910f, 1f), $"{_customSellName}");
            UiTextDisabled($"In Hangar: {available:N0}  |  Unit Price: {GameEngine.FormatCr(unitCr)} ({mult:0.00}x)");
            ImGui.Separator();

            ImGui.SetNextItemWidth(340f * scale);
            ImGui.SliderInt("##CustomSellSlider", ref _customSellQty, 1, available);
            ImGui.SetNextItemWidth(160f * scale);
            ImGui.InputInt("Units##CustomSellInput", ref _customSellQty, 1, Math.Max(10, available / 10));
            _customSellQty = Math.Clamp(_customSellQty, 1, available);

            if (ImGui.SmallButton("1##csp1")) _customSellQty = 1;
            if (available >= 10) { ImGui.SameLine(); if (ImGui.SmallButton("10##csp10")) _customSellQty = 10; }
            if (available >= 100) { ImGui.SameLine(); if (ImGui.SmallButton("100##csp100")) _customSellQty = 100; }
            ImGui.SameLine();
            if (ImGui.SmallButton("25%##csp25")) _customSellQty = Math.Max(1, available / 4);
            ImGui.SameLine();
            if (ImGui.SmallButton("50%##csp50")) _customSellQty = Math.Max(1, available / 2);
            ImGui.SameLine();
            if (ImGui.SmallButton("All##cspall")) _customSellQty = available;

            ImGui.Spacing();
            payoutCr = GameEngine.CalculateSellPayout(_customSellBasePrice, _customSellQty, mult);
            UiTextColored(new Vector4(0.20f, 0.85f, 0.45f, 1f), $"Payout: {GameEngine.FormatCr(payoutCr)}");
            ImGui.SameLine();
            UiTextDisabled($"(Remaining in hangar: {available - _customSellQty:N0})");

            ImGui.Separator();
            if (OrangeButton($"SELL {_customSellQty:N0} ({GameEngine.FormatCr(payoutCr)})##ConfirmCustomSell"))
            {
                ExecuteCustomSell(_customSellQty);
                ImGui.CloseCurrentPopup();
            }
            ImGui.SameLine();
            if (ImGui.Button("CANCEL##CancelCustomSell"))
            {
                ImGui.CloseCurrentPopup();
            }

            ImGui.EndPopup();
        }
    }

    private void DrawStarMapOverlay(GameState s, int width, int height, float scale)
    {
        var currentSys = GalaxyMap.SystemById.TryGetValue(s.CurrentSystemId, out var csys) ? csys : s.CurrentSystem;
        if (_lastMapRegion != currentSys.Region)
        {
            _lastMapRegion = currentSys.Region;
            _mapNeedsRegionAutoFocus = true;
        }

        BeginCenteredModal($"GALAXY STAR MAP — {currentSys.Region.ToUpperInvariant()} ({GalaxyMap.Systems.Count} SYSTEMS / 4 REGIONS)", width, height, 0.88f, 0.86f);
        if (ImGui.Button("CLOSE"))
        {
            _mapNeedsRegionAutoFocus = true;
            _engine.SetOverlay(ActiveOverlay.None);
        }

        // Region metadata (dynamic centroids from GalaxyMap.Systems)
        var regionMeta = new (string Name, uint BloomCol, uint BorderCol, uint TextCol)[]
        {
            ("Aurelia Core",     0x28F8BD38, 0x77F8BD38, 0xFFE8C858),
            ("Cinder Reach",     0x283FADFA, 0x773FADFA, 0xFF55BBFF),
            ("Obsidian Expanse", 0x2AF755A8, 0x77F755A8, 0xFFD98BFF),
            ("Abyssal Crown",    0x2E4444EF, 0x884444EF, 0xFF6B6BFF),
        };
        var regionCentroids = new Dictionary<string, Vector2>();
        foreach (var rm in regionMeta)
        {
            var rSys = GalaxyMap.Systems.Where(x => x.Region == rm.Name).ToList();
            if (rSys.Count > 0)
                regionCentroids[rm.Name] = new Vector2(rSys.Average(x => x.MapX), rSys.Average(x => x.MapY));
            else
                regionCentroids[rm.Name] = new Vector2(0.55f, 0.48f);
        }

        var availPre = ImGui.GetContentRegionAvail();
        float estMapH = Math.Max(160f, availPre.Y - 135f * scale);

        void FocusOnPoint(float mapX, float mapY, float targetZoom)
        {
            _mapZoom = targetZoom;
            float baseScaleTarget = Math.Min(availPre.X, estMapH) * 1.05f * _mapZoom;
            _mapPan = new Vector2(-(mapX - 0.55f) * baseScaleTarget, -(mapY - 0.48f) * baseScaleTarget);
        }

        ImGui.SameLine();
        if (OrangeSmallButton("MY REGION##focusmyreg"))
        {
            var rc = regionCentroids[currentSys.Region];
            FocusOnPoint(rc.X, rc.Y, 1.75f);
        }
        ImGui.SameLine();
        if (ImGui.SmallButton("FULL GALAXY##resetgal"))
        {
            _mapPan = Vector2.Zero;
            _mapZoom = 1.0f;
        }
        ImGui.SameLine();
        UiTextDisabled("| Regions:");
        foreach (var rm in regionMeta)
        {
            ImGui.SameLine();
            bool isMyReg = rm.Name == currentSys.Region;
            string btnLbl = isMyReg ? $"* {rm.Name}##reg_{rm.Name}" : $"{rm.Name}##reg_{rm.Name}";
            if (ImGui.SmallButton(btnLbl))
            {
                var rc = regionCentroids[rm.Name];
                FocusOnPoint(rc.X, rc.Y, 1.75f);
            }
        }
        ImGui.Separator();

        var avail = ImGui.GetContentRegionAvail();
        float mapH = Math.Max(140f, avail.Y - 115f * scale);
        var origin = ImGui.GetCursorScreenPos();
        var mapMax = new Vector2(origin.X + avail.X, origin.Y + mapH);
        var dl = ImGui.GetWindowDrawList();

        // Auto-focus on player's current region on first frame open
        if (_mapNeedsRegionAutoFocus)
        {
            _mapNeedsRegionAutoFocus = false;
            var rc = regionCentroids[currentSys.Region];
            _mapZoom = 1.75f;
            float initScale = Math.Min(avail.X, mapH) * 1.05f * _mapZoom;
            _mapPan = new Vector2(-(rc.X - 0.55f) * initScale, -(rc.Y - 0.48f) * initScale);
        }

        // Deep-space canvas background & border
        dl.AddRectFilled(origin, mapMax, 0xFF070A12, 8f);
        dl.AddRect(origin, mapMax, 0xFF332C2C, 8f);

        // Invisible button for capturing mouse drag and scroll inside map area
        ImGui.SetCursorScreenPos(origin);
        ImGui.InvisibleButton("##StarmapCanvas", new Vector2(avail.X, mapH));
        bool isHovered = ImGui.IsItemHovered();

        if (isHovered)
        {
            float wheel = ImGui.GetIO().MouseWheel;
            if (wheel != 0)
            {
                _mapZoom = Math.Clamp(_mapZoom + wheel * 0.18f, 0.55f, 3.5f);
            }
            if (ImGui.IsMouseDragging(ImGuiMouseButton.Left))
            {
                _mapPan += ImGui.GetIO().MouseDelta;
            }
        }

        float baseScale = Math.Min(avail.X, mapH) * 1.05f * _mapZoom;
        Vector2 centerPos = new(origin.X + avail.X * 0.5f + _mapPan.X, origin.Y + mapH * 0.5f + _mapPan.Y);

        Vector2 MapToScreen(float mx, float my) =>
            new(centerPos.X + (mx - 0.55f) * baseScale, centerPos.Y + (my - 0.48f) * baseScale);

        Vector2 SysPos(StarSystemDef sys) => MapToScreen(sys.MapX, sys.MapY);

        dl.PushClipRect(origin + new Vector2(1f, 1f), mapMax - new Vector2(1f, 1f), true);

        // 1) Deterministic deep-space starfield
        for (int i = 0; i < 95; i++)
        {
            uint h = (uint)(i * 2654435761u ^ 0x9E3779B9u);
            float sx = (h & 0xFFFF) / 65535f;
            float sy = ((h >> 16) & 0xFFFF) / 65535f;
            float br = 0.25f + ((i * 37) % 100) / 140f;
            uint alpha = (uint)(br * 70f) << 24;
            dl.AddCircleFilled(new Vector2(origin.X + sx * avail.X, origin.Y + sy * mapH), 1.15f * scale, alpha | 0x00DCE8FF, 6);
        }

        // 2) Subtle astrogation coordinate grid
        for (int gx = 1; gx <= 7; gx++)
        {
            float x = origin.X + avail.X * gx / 8f;
            dl.AddLine(new Vector2(x, origin.Y), new Vector2(x, mapMax.Y), 0x12F8BD38, 1f);
        }
        for (int gy = 1; gy <= 4; gy++)
        {
            float y = origin.Y + mapH * gy / 5f;
            dl.AddLine(new Vector2(origin.X, y), new Vector2(mapMax.X, y), 0x12F8BD38, 1f);
        }

        // 3) Regional Nebula Blooms, Territory Rings & Labels
        float timeSec = (float)(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() % 600_000L) / 1000f;
        float pulse = 0.5f + 0.5f * MathF.Sin(timeSec * 3.2f);

        foreach (var rm in regionMeta)
        {
            var rSystems = GalaxyMap.Systems.Where(x => x.Region == rm.Name).ToList();
            if (rSystems.Count == 0) continue;
            var rc = regionCentroids[rm.Name];
            var rp = MapToScreen(rc.X, rc.Y);

            // Compute bounding radius around this region's systems
            float maxDist = 0f;
            foreach (var rs in rSystems)
            {
                float d = Vector2.Distance(rp, SysPos(rs));
                if (d > maxDist) maxDist = d;
            }
            float regionRad = Math.Max(maxDist + 42f * scale * Math.Clamp(_mapZoom, 0.7f, 1.4f), 85f * scale);
            bool isMyRegion = rm.Name == currentSys.Region;

            // Layered soft nebula bloom
            dl.AddCircleFilled(rp, regionRad * 1.12f, (rm.BloomCol & 0x00FFFFFF) | 0x14000000u, 48);
            dl.AddCircleFilled(rp, regionRad * 0.78f, rm.BloomCol, 40);
            dl.AddCircleFilled(rp, regionRad * 0.45f, (rm.BloomCol & 0x00FFFFFF) | 0x1C000000u, 32);

            // Regional territory boundary ring
            dl.AddCircle(rp, regionRad, isMyRegion ? rm.BorderCol : ((rm.BorderCol & 0x00FFFFFF) | 0x38000000u), 56, isMyRegion ? 2.0f * scale : 1.1f * scale);
            if (isMyRegion)
            {
                dl.AddCircle(rp, regionRad + 5f * scale, (rm.BorderCol & 0x00FFFFFF) | 0x26000000u, 56, 1.0f * scale);
            }

            // Region title banner above territory ring
            string regTitle = rm.Name.ToUpperInvariant();
            var titleSz = ImGui.CalcTextSize(regTitle);
            float labelY = Math.Max(origin.Y + 10f * scale, rp.Y - regionRad - 18f * scale);
            dl.AddText(new Vector2(rp.X - titleSz.X * 0.5f, labelY), isMyRegion ? 0xFFFFFFFF : rm.TextCol, regTitle);
            if (isMyRegion)
            {
                string subTag = "[YOUR REGION]";
                var subSz = ImGui.CalcTextSize(subTag);
                dl.AddText(new Vector2(rp.X - subSz.X * 0.5f, labelY + 13f * scale), 0xFF38BDF8, subTag);
            }
        }

        // Preview route from current system to selected system
        var chosen = _selectedMapSystemId != null && GalaxyMap.SystemById.TryGetValue(_selectedMapSystemId, out var cs) ? cs : s.CurrentSystem;
        var previewRoute = chosen.Id != s.CurrentSystemId
            ? new List<string> { s.CurrentSystemId }.Concat(GalaxyMap.FindRoute(s.CurrentSystemId, chosen.Id)).ToList()
            : new List<string>();

        // 4) Dual-layer Stargate Jump Lanes
        var drawn = new HashSet<string>();
        foreach (var sys in GalaxyMap.Systems)
        {
            var p1 = SysPos(sys);
            foreach (var conn in sys.Connections)
            {
                string key = string.CompareOrdinal(sys.Id, conn) < 0 ? $"{sys.Id}-{conn}" : $"{conn}-{sys.Id}";
                if (!drawn.Add(key) || !GalaxyMap.SystemById.TryGetValue(conn, out var other)) continue;
                var p2 = SysPos(other);

                bool onActiveRoute = s.AutopilotRoute.Contains(sys.Id) && s.AutopilotRoute.Contains(conn);
                bool onPreviewRoute = false;
                for (int ri = 0; ri < previewRoute.Count - 1; ri++)
                {
                    if ((previewRoute[ri] == sys.Id && previewRoute[ri + 1] == conn) ||
                        (previewRoute[ri] == conn && previewRoute[ri + 1] == sys.Id))
                    {
                        onPreviewRoute = true;
                        break;
                    }
                }
                bool crossRegion = sys.Region != other.Region;

                if (onActiveRoute)
                {
                    dl.AddLine(p1, p2, 0x442080F3, 7.5f * scale);
                    dl.AddLine(p1, p2, 0xFFD47800, 2.8f * scale);
                }
                else if (onPreviewRoute)
                {
                    dl.AddLine(p1, p2, 0x44F8BD38, 7.0f * scale);
                    dl.AddLine(p1, p2, 0xFFF8BD38, 2.4f * scale);
                }
                else
                {
                    uint laneCol = crossRegion ? 0x887788AA : 0x55556677;
                    dl.AddLine(p1, p2, laneCol, (crossRegion ? 1.8f : 1.3f) * scale);
                }
            }
        }

        // 5) Solar System Nodes (Star Core + Corona + Orbital Rings + Orbiting Moons/Belts)
        var mouse = ImGui.GetMousePos();
        bool isMouseClicked = isHovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left) && !ImGui.IsMouseDragging(ImGuiMouseButton.Left, 4f);

        foreach (var sys in GalaxyMap.Systems)
        {
            var p = SysPos(sys);
            uint col = sys.SecurityBand switch
            {
                SecurityBand.HighSec => 0xFF5EC522,
                SecurityBand.LowSec  => 0xFF3FADFA,
                _                    => 0xFF4444EF
            };
            bool isCurrent = sys.Id == s.CurrentSystemId;
            bool isSel = sys.Id == chosen.Id;
            bool isHome = sys.Id == s.HomeCitadelSystemId;
            bool isConquered = s.ConqueredSystems.ContainsKey(sys.Id);
            float zoomClamp = Math.Clamp(_mapZoom, 0.75f, 1.55f);
            float starRad = (isCurrent ? 7.5f : 5.5f) * scale * zoomClamp;

            // Miniature solar system orbital rings + orbiting planets/moons
            int orbits = Math.Clamp(sys.Moons.Count + 1, 2, 3);
            for (int oi = 1; oi <= orbits; oi++)
            {
                float orbitR = starRad + (5.5f * oi) * scale * zoomClamp;
                dl.AddCircle(p, orbitR, (col & 0x00FFFFFF) | 0x33000000u, 28, 1.0f);
                float angle = sys.SunAngleRad + oi * 2.1f + timeSec * (0.35f / oi);
                var bodyPos = new Vector2(p.X + MathF.Cos(angle) * orbitR, p.Y + MathF.Sin(angle) * orbitR);
                float bodyR = (oi == 1 ? 1.8f : 1.4f) * scale * Math.Clamp(_mapZoom, 0.8f, 1.3f);
                dl.AddCircleFilled(bodyPos, bodyR, 0xFFD8E2F0, 8);
            }

            // Star corona & bright core
            dl.AddCircleFilled(p, starRad * 1.9f, (col & 0x00FFFFFF) | 0x30000000u, 20);
            dl.AddCircleFilled(p, starRad, col, 20);
            dl.AddCircleFilled(p, starRad * 0.42f, 0xEEFFFFFF, 12);

            // Status rings
            if (isConquered) dl.AddCircle(p, starRad + 15f * scale * zoomClamp, 0xCC3FADFA, 28, 1.5f * scale);
            if (isHome) dl.AddCircle(p, starRad + 12f * scale * zoomClamp, 0xDD5EC522, 28, 1.6f * scale);
            if (isCurrent)
            {
                float pulseR = starRad + (10f + pulse * 4f) * scale * zoomClamp;
                dl.AddCircle(p, pulseR, 0xFFF8BD38, 28, 2.2f * scale);
            }
            if (isSel)
            {
                dl.AddCircle(p, starRad + 8f * scale * zoomClamp, 0xFFFFFFFF, 24, 1.8f * scale);
            }

            // Crisp centered system name & security below solar system
            string nameLbl = sys.Name;
            string secLbl = GameEngine.FormatSec(sys.Security);
            var nameSz = ImGui.CalcTextSize(nameLbl);
            var secSz = ImGui.CalcTextSize(secLbl);
            float textBaseY = p.Y + starRad + (5.5f * orbits + 4f) * scale * zoomClamp;
            dl.AddText(new Vector2(p.X - nameSz.X * 0.5f, textBaseY), (isCurrent || isSel) ? 0xFFFFFFFF : 0xFFE2E6F0, nameLbl);
            dl.AddText(new Vector2(p.X - secSz.X * 0.5f, textBaseY + 12f * scale), col, secLbl);

            if (isMouseClicked && Vector2.Distance(mouse, p) < Math.Max(22f * scale, starRad + 16f))
            {
                _selectedMapSystemId = sys.Id;
            }
        }

        dl.PopClipRect();

        // Draw Zoom / Control Overlay Buttons on Top Right of Map
        ImGui.SetCursorScreenPos(new Vector2(origin.X + avail.X - 188f * scale, origin.Y + 8f * scale));
        if (ImGui.Button("+##mapzp", new Vector2(28f * scale, 24f * scale))) _mapZoom = Math.Min(3.5f, _mapZoom * 1.2f);
        ImGui.SameLine();
        if (ImGui.Button("-##mapzm", new Vector2(28f * scale, 24f * scale))) _mapZoom = Math.Max(0.55f, _mapZoom / 1.2f);
        ImGui.SameLine();
        if (ImGui.Button("Region##mapreg", new Vector2(56f * scale, 24f * scale)))
        {
            var rc = regionCentroids[currentSys.Region];
            FocusOnPoint(rc.X, rc.Y, 1.75f);
        }
        ImGui.SameLine();
        if (ImGui.Button("All##mapall", new Vector2(40f * scale, 24f * scale))) { _mapPan = Vector2.Zero; _mapZoom = 1.0f; }

        // Sector Information Card & Autopilot Actions
        ImGui.SetCursorScreenPos(new Vector2(origin.X, origin.Y + mapH + 6f));
        var route = GalaxyMap.FindRoute(s.CurrentSystemId, chosen.Id);
        UiTextColored(new Vector4(0.169f, 0.584f, 0.910f, 1f), $"{chosen.Name} — {chosen.Region} [{chosen.SecurityBandLabel} {GameEngine.FormatSec(chosen.Security)}]");
        UiTextDisabled($"Starport: {chosen.StationName ?? $"{chosen.Name} Sanctuary"}  |  Market: {chosen.MarketPriceMultiplier:0.00}x  |  Belts: {chosen.BeltCount}  |  Moons: {chosen.Moons.Count}");
        UiTextDisabled($"Available Ores: {string.Join(", ", chosen.AvailableOres().Select(o => ResourceCatalog.Ore(o).DisplayName))}");
        if (chosen.Moons.Count > 0)
        {
            UiTextDisabled($"Moons: {string.Join(", ", chosen.Moons.Select(m => $"{m.Name} ({m.OreType})"))}");
        }

        if (chosen.Id != s.CurrentSystemId)
        {
            if (s.JumpPortalMapMode || (s.ActiveShip.ShipClass == ShipClass.Hauler && s.FlightMode != FlightMode.Docked))
            {
                ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.55f, 0.20f, 0.92f, 1f));
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.68f, 0.32f, 1.0f, 1f));
                if (ImGui.Button($"OPEN SINGULARITY JUMP PORTAL -> {chosen.StationName ?? chosen.Name}"))
                {
                    _engine.ExecuteJumpPortalToSystem(chosen.Id);
                }
                ImGui.PopStyleColor(2);
            }
            else if (OrangeButton($"ENGAGE AUTOPILOT ({route.Count} JUMPS)"))
            {
                _engine.SetAutopilotDestination(chosen.Id);
            }
            ImGui.SameLine();
            if (ImGui.Button("CENTER ON MAP"))
            {
                float normX = chosen.MapX - 0.55f;
                float normY = chosen.MapY - 0.48f;
                _mapPan = new Vector2(-normX * baseScale, -normY * baseScale);
            }
        }
        else
        {
            UiTextColored(new Vector4(0.2f, 0.8f, 0.95f, 1f), "You are currently located in this system.");
        }

        ImGui.End();
    }

    private void DrawSkillsOverlay(GameState s, int width, int height, float scale)
    {
        BeginCenteredModal($"NEURAL SKILL TRAINING ({s.ActiveTrainings.Count}/{s.MaxConcurrentSkillTrainings()} SLOTS)", width, height, 0.90f, 0.88f);
        if (ImGui.Button("CLOSE")) _engine.SetOverlay(ActiveOverlay.None);
        ImGui.SameLine();
        bool autoTrain = s.Settings.AutoTrainSkills;
        if (ArcadeToggleButton(autoTrain ? "AUTO-TRAIN PLAN: ON##AutoTrain" : "AUTO-TRAIN PLAN: OFF##AutoTrain", autoTrain, new Vector4(0.13f, 0.80f, 0.45f, 1f), new Vector2(0f, 0f)))
            _engine.SetAutoTrainSkills(!autoTrain);
        ImGui.SameLine();
        UiTextColored(new Vector4(0.98f, 0.72f, 0.25f, 1f), $"  Credit Reserve Buffer: {GameEngine.FormatCr(s.Settings.SkillReserveCredits)}");

        // Reserve buffer presets (0 to 9B)
        (string Lbl, long Val)[] reservePresets =
        {
            ("0", 0L), ("500K", 500_000L), ("1M", 1_000_000L), ("5M", 5_000_000L),
            ("25M", 25_000_000L), ("100M", 100_000_000L), ("1B", 1_000_000_000L), ("9B", 9_000_000_000L)
        };
        UiTextDisabled("Reserve:");
        foreach (var (lbl, val) in reservePresets)
        {
            ImGui.SameLine(0f, 5f * scale);
            if (ArcadeToggleButton($"{lbl}##res_{lbl}", s.Settings.SkillReserveCredits == val, new Vector4(0.22f, 0.74f, 0.97f, 1f), new Vector2(0f, 22f * scale)))
                _engine.SetSkillReserveCredits(val);
        }
        ImGui.Separator();

        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        // Progressive ordering: earliest needed starter skills at the top, endgame at the bottom
        var col0 = new[]
        {
            SkillType.Mining, SkillType.OreCompression, SkillType.Reprocessing,
            SkillType.StripMining, SkillType.Manufacturing, SkillType.MoonHarvesting
        };
        var col1 = new[]
        {
            SkillType.FrigatePiloting, SkillType.IndustrialPiloting, SkillType.CruiserPiloting,
            SkillType.BattleshipPiloting, SkillType.Sovereignty, SkillType.CapitalPiloting
        };
        var col2 = new[]
        {
            SkillType.Gunnery, SkillType.ShieldOps, SkillType.ArmorOps,
            SkillType.Capacitor, SkillType.Exploration, SkillType.NeuralMultitasking,
            SkillType.DroneOps
        };

        var columns = new (string Header, Vector4 Color, SkillType[] Skills)[]
        {
            ("INDUSTRY & HARVESTING", new Vector4(0.169f, 0.584f, 0.910f, 1f), col0),
            ("PILOTING & CONQUEST", new Vector4(0.22f, 0.74f, 0.97f, 1f), col1),
            ("COMBAT, DEFENSE & TECH", new Vector4(0.75f, 0.52f, 0.98f, 1f), col2)
        };

        if (ImGui.BeginTable("##SkillsNoScrollGrid", 3, ImGuiTableFlags.SizingStretchSame | ImGuiTableFlags.PadOuterX))
        {
            ImGui.TableNextRow();
            for (int c = 0; c < 3; c++)
            {
                ImGui.TableSetColumnIndex(c);
                var (header, colAccent, skillList) = columns[c];
                UiTextColored(colAccent, header);
                ImGui.Separator();

                var dl = ImGui.GetWindowDrawList();
                foreach (var st in skillList)
                {
                    if (!ResourceCatalog.SkillByType.TryGetValue(st, out var sk)) continue;
                    int lvl = s.SkillLevels.GetValueOrDefault(sk.Type, 0);
                    var tr = s.ActiveTrainings.FirstOrDefault(t => t.Skill == sk.Type);

                    var pMin = ImGui.GetCursorScreenPos();
                    float cardW = ImGui.GetContentRegionAvail().X;
                    var accent = tr != null
                        ? new Vector4(0.22f, 0.74f, 0.97f, 1f)
                        : lvl >= 5
                            ? new Vector4(0.20f, 0.88f, 0.48f, 1f)
                            : colAccent;

                    ImGui.BeginGroup();
                    ImGui.Dummy(new Vector2(cardW, 3f * scale));
                    ImGui.Indent(8f * scale);

                    // Line 1: Name + Level
                    UiTextColored(accent, sk.DisplayName);
                    ImGui.SameLine();
                    UiTextDisabled($"Lv.{lvl}/5");

                    // Line 2: Bonus + Action button
                    if (tr != null)
                    {
                        long rem = Math.Max(0, (tr.EndsAtMs - now) / 1000L);
                        UiTextColored(new Vector4(0.22f, 0.74f, 0.97f, 1f), $"Lv.{tr.TargetLevel} ({GameEngine.FormatDuration(rem)})");
                        ImGui.SameLine();
                        if (ImGui.SmallButton($"CANCEL##{sk.Type}")) _engine.CancelSkillTraining(sk.Type);
                    }
                    else if (lvl < 5)
                    {
                        long dur = ResourceCatalog.SkillTrainingDurationSec(sk.Type, lvl);
                        long cost = ResourceCatalog.SkillTrainingCost(sk.Type, lvl + 1);
                        bool canAfford = s.Credits >= cost;
                        if (canAfford)
                        {
                            if (OrangeSmallButton($"TRAIN Lv.{lvl + 1} ({GameEngine.FormatCr(cost)} • {GameEngine.FormatDuration(dur)})##{sk.Type}"))
                                _engine.StartSkillTraining(sk.Type);
                        }
                        else
                        {
                            ImGui.BeginDisabled();
                            ImGui.SmallButton($"NEED {GameEngine.FormatCr(cost)} ({GameEngine.FormatDuration(dur)})##{sk.Type}");
                            ImGui.EndDisabled();
                        }
                        ImGui.SameLine();
                        UiTextDisabled(sk.BonusPerLevel);
                    }
                    else
                    {
                        UiTextColored(new Vector4(0.20f, 0.88f, 0.48f, 1f), "MAXED");
                        ImGui.SameLine();
                        UiTextDisabled(sk.BonusPerLevel);
                    }

                    ImGui.Unindent(8f * scale);
                    ImGui.Dummy(new Vector2(cardW, 3f * scale));
                    ImGui.EndGroup();

                    var pMax = new Vector2(pMin.X + cardW, ImGui.GetItemRectMax().Y);
                    dl.AddRect(pMin, pMax, ImGui.ColorConvertFloat4ToU32(new Vector4(accent.X, accent.Y, accent.Z, 0.35f)), 5f * scale);
                    dl.AddRectFilled(pMin, new Vector2(pMin.X + 3f * scale, pMax.Y), ImGui.ColorConvertFloat4ToU32(accent), 2f * scale);

                    // Draw 5 mini level pips in top-right of card
                    float pipW = 8f * scale;
                    float pipH = 4f * scale;
                    float pipGap = 3f * scale;
                    float totalPipW = 5 * pipW + 4 * pipGap;
                    float pipX0 = pMax.X - totalPipW - 8f * scale;
                    float pipY = pMin.Y + 7f * scale;
                    for (int p = 0; p < 5; p++)
                    {
                        uint pipCol = p < lvl
                            ? ImGui.ColorConvertFloat4ToU32(accent)
                            : (tr != null && p == lvl)
                                ? ImGui.ColorConvertFloat4ToU32(new Vector4(0.22f, 0.74f, 0.97f, 0.65f))
                                : ImGui.ColorConvertFloat4ToU32(new Vector4(0.25f, 0.25f, 0.30f, 0.85f));
                        dl.AddRectFilled(new Vector2(pipX0 + p * (pipW + pipGap), pipY),
                            new Vector2(pipX0 + p * (pipW + pipGap) + pipW, pipY + pipH), pipCol, 1.5f);
                    }

                    if (ImGui.IsItemHovered())
                    {
                        ImGui.BeginTooltip();
                        UiTextColored(accent, $"{sk.DisplayName} [{sk.Category}] — Lv.{lvl}/5");
                        ImGui.TextUnformatted(sk.Description);
                        UiTextColored(new Vector4(0.20f, 0.88f, 0.48f, 1f), $"Bonus: {sk.BonusPerLevel}");
                        ImGui.EndTooltip();
                    }

                    ImGui.Dummy(new Vector2(0, 3f * scale));
                }
            }
            ImGui.EndTable();
        }
        ImGui.End();
    }

    private void DrawMoonsOverlay(GameState s, int width, int height, float scale)
    {
        BeginCenteredModal("MOON HARVESTING & PASSIVE EXTRACTORS", width, height, 0.70f, 0.75f);
        if (ImGui.Button("CLOSE")) _engine.SetOverlay(ActiveOverlay.None);
        int moonLvl = s.SkillLevels.GetValueOrDefault(SkillType.MoonHarvesting, 0);
        ImGui.SameLine();
        if (moonLvl < 1)
        {
            UiTextColored(new Vector4(0.96f, 0.35f, 0.35f, 1f), "  |  REQUIRES MOON HARVESTING SKILL (LVL 1+) — Train Moon Harvesting in SKILLS menu to unlock!");
        }
        else
        {
            string capLabel = moonLvl >= 5 ? "Unlimited" : moonLvl.ToString();
            UiTextDisabled($"  |  Active Extractors: {s.MoonExtractors.Count} / {capLabel}  |  Moon Harvesting Lv.{moonLvl} (+{(moonLvl - 1) * 14}% yield)");
        }
        ImGui.Separator();

        UiTextColored(new Vector4(0.000f, 0.471f, 0.831f, 1f), $"MOONS IN {s.CurrentSystem.Name.ToUpperInvariant()}");
        if (s.CurrentSystem.Moons.Count == 0)
            UiTextDisabled("No moons detected in this sector.");
        foreach (var moon in s.CurrentSystem.Moons)
        {
            bool scanned = s.ScannedMoonIds.Contains(moon.Id);
            bool deployed = s.MoonExtractors.ContainsKey(moon.Id);
            UiBulletText($"{moon.Name} — {(scanned ? $"{ResourceCatalog.MoonOre(moon.OreType).DisplayName} ({moon.Richness:0.00}x)" : "UNSCANNED (Press SCAN [S])")}");
            if (scanned && !deployed)
            {
                ImGui.SameLine();
                if (moonLvl < 1)
                {
                    ImGui.BeginDisabled();
                    ImGui.SmallButton($"REQUIRES SKILL LVL 1##{moon.Id}");
                    ImGui.EndDisabled();
                }
                else
                {
                    if (OrangeSmallButton($"DEPLOY EXTRACTOR (500K CR)##{moon.Id}")) _engine.DeployMoonExtractor(s.CurrentSystemId, moon);
                }
            }
        }

        ImGui.Separator();
        UiTextColored(new Vector4(0.22f, 0.74f, 0.97f, 1f), "ACTIVE EXTRACTORS");
        if (s.MoonExtractors.Count > 0)
        {
            ImGui.SameLine();
            if (GreenSmallButton("COLLECT ALL ORE"))
            {
                _engine.CollectAllMoonExtractors();
            }
        }
        foreach (var ext in s.MoonExtractors.Values.ToList())
        {
            UiText($"{ext.MoonName} [Lv.{ext.Level}] — {ResourceCatalog.MoonOre(ext.OreType).DisplayName}: {ext.StoredUnits}/{ext.MaxStorageUnits}");
            ImGui.SameLine();
            if (OrangeSmallButton($"COLLECT##{ext.MoonId}")) _engine.CollectMoonExtractor(ext.MoonId);
            if (ext.Level < 5)
            {
                ImGui.SameLine();
                if (ImGui.SmallButton($"UPGRADE ({GameEngine.FormatCr(500_000L * (ext.Level + 1))})##{ext.MoonId}")) _engine.UpgradeMoonExtractor(ext.MoonId);
            }
            ImGui.SameLine();
            if (DangerSmallButton($"TAKE OFFLINE##{ext.MoonId}"))
            {
                _engine.TakeMoonExtractorOffline(ext.MoonId);
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Take extractor offline. Any stored moon ore is collected into Hangar.");
        }
        ImGui.End();
    }

    private void DrawConquestOverlay(GameState s, int width, int height, float scale)
    {
        BeginCenteredModal("SOVEREIGNTY & SECTOR CONQUEST", width, height, 0.68f, 0.72f);
        if (ImGui.Button("CLOSE")) _engine.SetOverlay(ActiveOverlay.None);
        ImGui.SameLine();
        UiTextColored(new Vector4(0.20f, 0.90f, 0.48f, 1f),
            $"PASSIVE SOV TAX INCOME: +{GameEngine.FormatCr(_engine.EstimateSovIncomePerHour(s))} / hr  (Earned automatically online & while AFK/offline!)");
        ImGui.Separator();
        if (s.ConqueredSystems.Count == 0)
        {
            UiTextWrapped("You hold no sovereign sectors yet. Warp to a Sovereignty Beacon in Border-Sec or Void-Sec, destroy its defenders, and claim it!");
        }
        foreach (var conq in s.ConqueredSystems.Values.ToList())
        {
            string name = GalaxyMap.SystemById.TryGetValue(conq.SystemId, out var sys) ? sys.Name : conq.SystemId;
            UiTextColored(new Vector4(0.169f, 0.584f, 0.910f, 1f), $"{name}  |  Outpost: {(conq.HasOutpost ? "YES" : "NO")}  |  Ore Lv.{conq.OreUpgradeLevel}/3  |  Anom Lv.{conq.AnomalyUpgradeLevel}/3  |  Def Lv.{conq.DefenseLevel}/3");
            if (!conq.HasOutpost && OrangeSmallButton($"BUILD OUTPOST (12M)##{conq.SystemId}")) _engine.UpgradeConqueredSystem(conq.SystemId, "outpost");
            ImGui.SameLine();
            if (conq.OreUpgradeLevel < 3 && ImGui.SmallButton($"ORE ARRAY (4M)##{conq.SystemId}")) _engine.UpgradeConqueredSystem(conq.SystemId, "ore");
            ImGui.SameLine();
            if (conq.AnomalyUpgradeLevel < 3 && ImGui.SmallButton($"ANOM HUB (4M)##{conq.SystemId}")) _engine.UpgradeConqueredSystem(conq.SystemId, "anomaly");
            ImGui.SameLine();
            if (conq.DefenseLevel < 3 && ImGui.SmallButton($"DEF GRID (4M)##{conq.SystemId}")) _engine.UpgradeConqueredSystem(conq.SystemId, "defense");
            ImGui.Separator();
        }
        ImGui.End();
    }

    private int _assetCategoryFilter; // 0=All, 1=Modules, 2=Ores, 3=Minerals, 4=Moon, 5=Loot, 6=Ships
    private int _assetSortMode;       // 0=Value Desc, 1=Value Asc, 2=Name A-Z, 3=Qty Desc, 4=Category
    private int _assetHeaderSortCol = 3; // 0=Item, 1=Location, 2=Qty, 3=Value
    private bool _assetHeaderSortAsc;
    private string _assetSearch = "";
    private int _shipCargoFilter;     // 0=All, 1=Ores, 2=Moon Ores, 3=Loot
    private int _shipCargoSortCol = 4; // 0=Item, 1=Type, 2=Qty, 3=Volume, 4=Est. Value
    private bool _shipCargoSortAsc;
    private bool _cargoShowAllAssetsInSpace;
    private bool _cargoLastDockedState;

    private sealed record AssetRow(
        string Key,
        string Name,
        string Category,
        string Location,
        int Qty,
        long UnitValue,
        long TotalValue,
        Vector4 Color,
        string? VaultModuleId = null,
        ModuleCategory? ModCat = null
    );

    private sealed record ShipCargoRow(string Key, string Name, string Category, int Qty, double VolumeM3, long TotalValue, Vector4 Color);

    private void DrawShipCargoHoldOverlay(GameState s, int width, int height, float scale)
    {
        BeginCenteredModal("SHIP CARGO HOLD", width, height, 0.68f, 0.72f);
        if (ImGui.Button("CLOSE")) _engine.SetOverlay(ActiveOverlay.None);
        ImGui.SameLine();
        if (ImGui.Button("ALL ASSETS")) _cargoShowAllAssetsInSpace = true;
        ImGui.SameLine();
        UiTextDisabled($"Active Ship: {s.ActiveShip.Name} ({s.ActiveShip.ClassLabel})");
        ImGui.Separator();

        double usedM3 = s.OreHoldUsedM3();
        double capM3 = s.OreHoldCapacityM3();
        double pct = capM3 > 0 ? Math.Clamp(usedM3 / capM3, 0.0, 1.0) : 0.0;
        var barColor = pct >= 0.90
            ? new Vector4(0.94f, 0.27f, 0.27f, 1f)
            : (pct >= 0.75 ? new Vector4(0.95f, 0.55f, 0.16f, 1f) : new Vector4(0.22f, 0.74f, 0.97f, 1f));

        ImGui.PushStyleColor(ImGuiCol.PlotHistogram, barColor);
        ImGui.ProgressBar((float)pct, new Vector2(-1f, 20f * scale), $"HOLD CAPACITY: {usedM3:0.1} / {capM3:0.1} m3  ({pct * 100.0:0}%)");
        ImGui.PopStyleColor();
        ImGui.Spacing();

        var shipRows = new List<ShipCargoRow>();
        foreach (var kv in s.OreHold.Where(kv => kv.Value > 0))
        {
            var info = ResourceCatalog.Ore(kv.Key);
            shipRows.Add(new ShipCargoRow($"s_ore_{kv.Key}", info.DisplayName, "ORES", kv.Value, info.VolumeM3 * kv.Value, info.BasePrice * kv.Value, HexToVec4(info.ColorHex)));
        }
        foreach (var kv in s.MoonHold.Where(kv => kv.Value > 0))
        {
            var info = ResourceCatalog.MoonOre(kv.Key);
            shipRows.Add(new ShipCargoRow($"s_moon_{kv.Key}", info.DisplayName, "MOON ORES", kv.Value, info.VolumeM3 * kv.Value, info.BasePrice * kv.Value, HexToVec4(info.ColorHex)));
        }
        foreach (var kv in s.LootHold.Where(kv => kv.Value > 0))
        {
            var info = ResourceCatalog.Loot(kv.Key);
            shipRows.Add(new ShipCargoRow($"s_loot_{kv.Key}", info.DisplayName, "LOOT", kv.Value, 2.0 * kv.Value, info.BasePrice * kv.Value, HexToVec4(info.ColorHex)));
        }

        string[] cats = { "ALL", "ORES", "MOON ORES", "LOOT" };
        for (int i = 0; i < cats.Length; i++)
        {
            if (i > 0) ImGui.SameLine(0f, 6f * scale);
            if (ArcadeToggleButton($"{cats[i]}##shipcat{i}", _shipCargoFilter == i, new Vector4(0.22f, 0.74f, 0.97f, 1f), new Vector2(0f, 24f * scale)))
                _shipCargoFilter = i;
        }

        string filterCat = _shipCargoFilter > 0 ? cats[_shipCargoFilter] : "";
        var filtered = shipRows
            .Where(r => string.IsNullOrEmpty(filterCat) || r.Category == filterCat)
            .OrderByDescending(r => r.TotalValue)
            .ThenBy(r => r.Name)
            .ToList();

        long totalVal = filtered.Sum(r => r.TotalValue);
        int totalUnits = filtered.Sum(r => r.Qty);
        ImGui.SameLine();
        UiTextColored(new Vector4(0.98f, 0.72f, 0.25f, 1f), $"  {filtered.Count} type(s) ({totalUnits:N0} units)  •  Est. Value: {GameEngine.FormatCr(totalVal)}");
        ImGui.Separator();

        ImGui.BeginChild("##ShipCargoScroll", new Vector2(0, 0), ImGuiChildFlags.None);
        if (filtered.Count == 0)
        {
            UiTextDisabled(shipRows.Count == 0
                ? "Ship cargo hold is empty. Mine asteroids, harvest moons, or loot wrecks in space."
                : $"No {filterCat.ToLowerInvariant()} currently in ship cargo hold.");
        }
        else if (ImGui.BeginTable("##ShipCargoTable", 5, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.Sortable))
        {
            ImGui.TableSetupColumn("ITEM", ImGuiTableColumnFlags.WidthStretch, 2.2f);
            ImGui.TableSetupColumn("TYPE", ImGuiTableColumnFlags.WidthFixed, 105f * scale);
            ImGui.TableSetupColumn("QTY", ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.PreferSortDescending, 85f * scale);
            ImGui.TableSetupColumn("VOLUME", ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.PreferSortDescending, 95f * scale);
            ImGui.TableSetupColumn("EST. VALUE", ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.DefaultSort | ImGuiTableColumnFlags.PreferSortDescending, 125f * scale);
            ImGui.TableHeadersRow();

            unsafe
            {
                var sortSpecs = ImGui.TableGetSortSpecs();
                if (sortSpecs.NativePtr != null && sortSpecs.SpecsDirty && sortSpecs.SpecsCount > 0)
                {
                    _shipCargoSortCol = sortSpecs.Specs.ColumnIndex;
                    _shipCargoSortAsc = sortSpecs.Specs.SortDirection == ImGuiSortDirection.Ascending;
                    sortSpecs.SpecsDirty = false;
                }
            }
            filtered = (_shipCargoSortCol, _shipCargoSortAsc) switch
            {
                (0, true)  => filtered.OrderBy(r => r.Name).ToList(),
                (0, false) => filtered.OrderByDescending(r => r.Name).ToList(),
                (1, true)  => filtered.OrderBy(r => r.Category).ThenByDescending(r => r.TotalValue).ToList(),
                (1, false) => filtered.OrderByDescending(r => r.Category).ThenByDescending(r => r.TotalValue).ToList(),
                (2, true)  => filtered.OrderBy(r => r.Qty).ThenBy(r => r.Name).ToList(),
                (2, false) => filtered.OrderByDescending(r => r.Qty).ThenByDescending(r => r.TotalValue).ToList(),
                (3, true)  => filtered.OrderBy(r => r.VolumeM3).ThenBy(r => r.Name).ToList(),
                (3, false) => filtered.OrderByDescending(r => r.VolumeM3).ThenByDescending(r => r.TotalValue).ToList(),
                (4, true)  => filtered.OrderBy(r => r.TotalValue).ThenBy(r => r.Name).ToList(),
                _          => filtered.OrderByDescending(r => r.TotalValue).ThenBy(r => r.Name).ToList()
            };

            foreach (var r in filtered)
            {
                ImGui.TableNextRow();
                ImGui.TableSetColumnIndex(0);
                UiTextColored(r.Color, r.Name);

                ImGui.TableSetColumnIndex(1);
                UiTextDisabled(r.Category);

                ImGui.TableSetColumnIndex(2);
                UiText($"{r.Qty:N0}");

                ImGui.TableSetColumnIndex(3);
                UiTextDisabled($"{r.VolumeM3:0.1} m3");

                ImGui.TableSetColumnIndex(4);
                UiTextColored(new Vector4(0.98f, 0.72f, 0.25f, 1f), GameEngine.FormatCr(r.TotalValue));
            }
            ImGui.EndTable();
        }
        ImGui.EndChild();
        ImGui.End();
    }

    private void DrawCargoOverlay(GameState s, int width, int height, float scale)
    {
        bool isDocked = s.FlightMode == FlightMode.Docked;
        if (isDocked != _cargoLastDockedState)
        {
            _cargoShowAllAssetsInSpace = false;
            _cargoLastDockedState = isDocked;
        }

        if (!isDocked && !_cargoShowAllAssetsInSpace)
        {
            DrawShipCargoHoldOverlay(s, width, height, scale);
            return;
        }

        BeginCenteredModal("ASSETS & INVENTORY MANAGER", width, height, 0.84f, 0.82f);
        if (ImGui.Button("CLOSE")) _engine.SetOverlay(ActiveOverlay.None);
        if (!isDocked)
        {
            ImGui.SameLine();
            if (ArcadeToggleButton("SHIP CARGO VIEW##BackToShipCargo", false, new Vector4(0.22f, 0.74f, 0.97f, 1f), new Vector2(0f, 0f)))
                _cargoShowAllAssetsInSpace = false;
        }
        ImGui.SameLine();
        UiTextDisabled($"Ship Ore Hold: {s.OreHoldUsedM3():0.0} / {s.OreHoldCapacityM3():0.0} m3   |   Vault Modules: {s.OwnedModuleIds.Count}   |   Ships: {s.OwnedShipIds.Count}");
        ImGui.Separator();

        // Category filter bar
        string[] cats = { "ALL", "MODULES", "ORES", "MINERALS", "MOON ORES", "LOOT", "SHIPS" };
        for (int i = 0; i < cats.Length; i++)
        {
            if (i > 0) ImGui.SameLine(0f, 6f * scale);
            if (ArcadeToggleButton($"{cats[i]}##assetcat{i}", _assetCategoryFilter == i, new Vector4(0.000f, 0.471f, 0.831f, 1f), new Vector2(0f, 26f * scale)))
                _assetCategoryFilter = i;
        }

        // Search + Sort bar
        ImGui.SetNextItemWidth(240f * scale);
        ImGui.InputTextWithHint("##AssetSearch", "Search assets by name...", ref _assetSearch, 64);
        ImGui.SameLine();
        UiTextDisabled("Sort:");
        ImGui.SameLine();
        string[] sorts = { "Value (High -> Low)", "Value (Low -> High)", "Name (A -> Z)", "Quantity (High -> Low)", "Category" };
        ImGui.SetNextItemWidth(190f * scale);
        if (ImGui.BeginCombo("##AssetSort", sorts[_assetSortMode]))
        {
            for (int i = 0; i < sorts.Length; i++)
                if (ImGui.Selectable(sorts[i], _assetSortMode == i)) _assetSortMode = i;
            ImGui.EndCombo();
        }

        // Gather all assets across Vault, Fitted, Ship Hold, Station Hangar, and Ships
        var rows = new List<AssetRow>();

        // 1. Vault Modules (sellable & fittable)
        foreach (var g in s.OwnedModuleIds.GroupBy(id => id))
        {
            if (!GameCatalog.ModuleById.TryGetValue(g.Key, out var mod)) continue;
            int qty = g.Count();
            rows.Add(new AssetRow($"vault_{mod.Id}", mod.Name, "MODULES", "MODULE VAULT", qty, mod.Price, mod.Price * qty,
                GetModuleAccentColor(mod.Category), mod.Id, mod.Category));
        }

        // 2. Fitted Modules on Active Ship
        foreach (var g in s.Modules.GroupBy(m => m.ModuleId))
        {
            if (!GameCatalog.ModuleById.TryGetValue(g.Key, out var mod)) continue;
            int qty = g.Count();
            rows.Add(new AssetRow($"fit_{mod.Id}", mod.Name, "MODULES", "FITTED", qty, mod.Price, mod.Price * qty,
                GetModuleAccentColor(mod.Category), null, mod.Category));
        }

        // 3. Raw Ores (Ship Hold + Station Hangar)
        foreach (var kv in s.OreHold.Where(kv => kv.Value > 0))
        {
            var info = ResourceCatalog.Ore(kv.Key);
            rows.Add(new AssetRow($"ship_ore_{kv.Key}", info.DisplayName, "ORES", "SHIP HOLD", kv.Value, info.BasePrice, info.BasePrice * kv.Value, HexToVec4(info.ColorHex)));
        }
        foreach (var kv in s.HangarOres.Where(kv => kv.Value > 0))
        {
            var info = ResourceCatalog.Ore(kv.Key);
            rows.Add(new AssetRow($"hgr_ore_{kv.Key}", info.DisplayName, "ORES", "STATION HANGAR", kv.Value, info.BasePrice, info.BasePrice * kv.Value, HexToVec4(info.ColorHex)));
        }

        // 4. Refined Minerals (Station Hangar)
        foreach (var kv in s.HangarMinerals.Where(kv => kv.Value > 0))
        {
            var info = ResourceCatalog.Mineral(kv.Key);
            rows.Add(new AssetRow($"hgr_min_{kv.Key}", info.DisplayName, "MINERALS", "STATION HANGAR", kv.Value, info.BasePrice, info.BasePrice * kv.Value, HexToVec4(info.ColorHex)));
        }

        // 5. Moon Ores (Ship Hold + Station Hangar)
        foreach (var kv in s.MoonHold.Where(kv => kv.Value > 0))
        {
            var info = ResourceCatalog.MoonOre(kv.Key);
            rows.Add(new AssetRow($"ship_moon_{kv.Key}", info.DisplayName, "MOON ORES", "SHIP HOLD", kv.Value, info.BasePrice, info.BasePrice * kv.Value, HexToVec4(info.ColorHex)));
        }
        foreach (var kv in s.HangarMoonOres.Where(kv => kv.Value > 0))
        {
            var info = ResourceCatalog.MoonOre(kv.Key);
            rows.Add(new AssetRow($"hgr_moon_{kv.Key}", info.DisplayName, "MOON ORES", "STATION HANGAR", kv.Value, info.BasePrice, info.BasePrice * kv.Value, HexToVec4(info.ColorHex)));
        }

        // 6. Loot (Ship Hold + Station Hangar)
        foreach (var kv in s.LootHold.Where(kv => kv.Value > 0))
        {
            var info = ResourceCatalog.Loot(kv.Key);
            rows.Add(new AssetRow($"ship_loot_{kv.Key}", info.DisplayName, "LOOT", "SHIP HOLD", kv.Value, info.BasePrice, info.BasePrice * kv.Value, HexToVec4(info.ColorHex)));
        }
        foreach (var kv in s.HangarLoot.Where(kv => kv.Value > 0))
        {
            var info = ResourceCatalog.Loot(kv.Key);
            rows.Add(new AssetRow($"hgr_loot_{kv.Key}", info.DisplayName, "LOOT", "STATION HANGAR", kv.Value, info.BasePrice, info.BasePrice * kv.Value, HexToVec4(info.ColorHex)));
        }

        // 7. Owned Ships
        foreach (var sid in s.OwnedShipIds)
        {
            if (!GameCatalog.ShipById.TryGetValue(sid, out var sh)) continue;
            string loc = sid == s.ActiveShipId ? "ACTIVE SHIP" : "SHIP HANGAR";
            rows.Add(new AssetRow($"ship_{sid}", $"{sh.Name} ({sh.ClassLabel})", "SHIPS", loc, 1, sh.Price, sh.Price, new Vector4(0.000f, 0.471f, 0.831f, 1f)));
        }

        // Filter
        string filterCat = _assetCategoryFilter > 0 ? cats[_assetCategoryFilter] : "";
        string q = _assetSearch.Trim();
        var filtered = rows.Where(r =>
            (string.IsNullOrEmpty(filterCat) || r.Category == filterCat) &&
            (string.IsNullOrEmpty(q) || r.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || r.Location.Contains(q, StringComparison.OrdinalIgnoreCase))
        ).ToList();

        // Sort
        filtered = _assetSortMode switch
        {
            1 => filtered.OrderBy(r => r.TotalValue).ThenBy(r => r.Name).ToList(),
            2 => filtered.OrderBy(r => r.Name).ToList(),
            3 => filtered.OrderByDescending(r => r.Qty).ThenByDescending(r => r.TotalValue).ToList(),
            4 => filtered.OrderBy(r => r.Category).ThenByDescending(r => r.TotalValue).ToList(),
            _ => filtered.OrderByDescending(r => r.TotalValue).ThenBy(r => r.Name).ToList()
        };

        long filteredValue = filtered.Sum(r => r.TotalValue);
        ImGui.SameLine();
        UiTextColored(new Vector4(0.22f, 0.74f, 0.97f, 1f), $"Showing {filtered.Count} item(s)  •  Total Value: {GameEngine.FormatCr(filteredValue)}");
        ImGui.Separator();

        ImGui.BeginChild("##AssetRowsScroll", new Vector2(0, 0), ImGuiChildFlags.None);
        if (filtered.Count == 0)
        {
            UiTextDisabled("No matching assets found.");
        }
        else if (ImGui.BeginTable("##AssetsTable", 5, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.Sortable))
        {
            ImGui.TableSetupColumn("ITEM", ImGuiTableColumnFlags.WidthStretch, 2.4f);
            ImGui.TableSetupColumn("LOCATION", ImGuiTableColumnFlags.WidthFixed, 125f * scale);
            ImGui.TableSetupColumn("QTY", ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.PreferSortDescending, 72f * scale);
            ImGui.TableSetupColumn("VALUE", ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.DefaultSort | ImGuiTableColumnFlags.PreferSortDescending, 120f * scale);
            ImGui.TableSetupColumn("ACTIONS", ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.NoSort, 185f * scale);
            ImGui.TableHeadersRow();

            unsafe
            {
                var sortSpecs = ImGui.TableGetSortSpecs();
                if (sortSpecs.NativePtr != null && sortSpecs.SpecsDirty && sortSpecs.SpecsCount > 0)
                {
                    _assetHeaderSortCol = sortSpecs.Specs.ColumnIndex;
                    _assetHeaderSortAsc = sortSpecs.Specs.SortDirection == ImGuiSortDirection.Ascending;
                    sortSpecs.SpecsDirty = false;
                    // Keep dropdown roughly synced when clicking matching columns
                    _assetSortMode = (_assetHeaderSortCol, _assetHeaderSortAsc) switch
                    {
                        (3, false) => 0,
                        (3, true) => 1,
                        (0, true) => 2,
                        (2, false) => 3,
                        _ => _assetSortMode
                    };
                }
            }
            filtered = (_assetHeaderSortCol, _assetHeaderSortAsc) switch
            {
                (0, true)  => filtered.OrderBy(r => r.Name).ToList(),
                (0, false) => filtered.OrderByDescending(r => r.Name).ToList(),
                (1, true)  => filtered.OrderBy(r => r.Location).ThenByDescending(r => r.TotalValue).ToList(),
                (1, false) => filtered.OrderByDescending(r => r.Location).ThenByDescending(r => r.TotalValue).ToList(),
                (2, true)  => filtered.OrderBy(r => r.Qty).ThenBy(r => r.Name).ToList(),
                (2, false) => filtered.OrderByDescending(r => r.Qty).ThenByDescending(r => r.TotalValue).ToList(),
                (3, true)  => filtered.OrderBy(r => r.TotalValue).ThenBy(r => r.Name).ToList(),
                _          => filtered.OrderByDescending(r => r.TotalValue).ThenBy(r => r.Name).ToList()
            };

            var dl = ImGui.GetWindowDrawList();
            foreach (var r in filtered)
            {
                ImGui.TableNextRow();
                ImGui.PushID(r.Key);

                ImGui.TableSetColumnIndex(0);
                if (r.ModCat.HasValue)
                {
                    var p = ImGui.GetCursorScreenPos();
                    DrawModuleIcon(dl, new Vector2(p.X + 9f * scale, p.Y + 9f * scale), 7.5f * scale, r.ModCat.Value, r.Color, scale);
                    ImGui.Dummy(new Vector2(20f * scale, 18f * scale));
                    ImGui.SameLine(0f, 4f * scale);
                }
                UiTextColored(r.Color, r.Name);

                ImGui.TableSetColumnIndex(1);
                UiTextDisabled(r.Location);

                ImGui.TableSetColumnIndex(2);
                UiText($"{r.Qty:N0}");

                ImGui.TableSetColumnIndex(3);
                UiTextColored(new Vector4(0.98f, 0.72f, 0.25f, 1f), GameEngine.FormatCr(r.TotalValue));

                ImGui.TableSetColumnIndex(4);
                if (r.VaultModuleId != null)
                {
                    if (isDocked)
                    {
                        if (OrangeSmallButton("FIT##a"))
                            _engine.FitModuleFromVault(r.VaultModuleId);
                        ImGui.SameLine(0f, 4f * scale);
                    }
                    long sellPrice = Math.Max(1_000L, (long)Math.Round(r.UnitValue * 0.70));
                    if (ImGui.SmallButton($"SELL ({GameEngine.FormatCr(sellPrice)})##a"))
                        _engine.SellVaultModule(r.VaultModuleId);
                    if (r.Qty > 1)
                    {
                        ImGui.SameLine(0f, 4f * scale);
                        if (ImGui.SmallButton($"ALL##a"))
                            _engine.SellAllVaultModules(r.VaultModuleId);
                    }
                }
                else
                {
                    UiTextDisabled("—");
                }

                ImGui.PopID();
            }
            ImGui.EndTable();
        }
        ImGui.EndChild();
        ImGui.End();
    }

    private void DrawWealthOverlay(GameState s, int width, int height, float scale)
    {
        BeginCenteredModal("COMMANDER TELEMETRY & NET WORTH", width, height, 0.56f, 0.62f);
        if (ImGui.Button("CLOSE")) _engine.SetOverlay(ActiveOverlay.None);
        ImGui.Separator();
        UiTextColored(new Vector4(0.169f, 0.584f, 0.910f, 1f), $"Estimated Net Worth: {GameEngine.FormatCr(s.EstimateNetWorth())}");
        UiBulletText($"Liquid Credits: {GameEngine.FormatCr(s.Credits)}");
        UiBulletText($"Lifetime Mining: {GameEngine.FormatCr(s.Wealth.LifetimeMiningCr)} ({s.Wealth.TotalOreMinedM3:N1} m3)");
        UiBulletText($"Lifetime Ratting: {GameEngine.FormatCr(s.Wealth.LifetimeRattingCr)} ({s.Wealth.TotalRatsDestroyed:N0} pirates)");
        UiBulletText($"Lifetime Moon Harvesting: {GameEngine.FormatCr(s.Wealth.LifetimeMoonCr)}");
        UiBulletText($"Lifetime Exploration: {GameEngine.FormatCr(s.Wealth.LifetimeStashCr)} ({s.Wealth.TotalStashesCracked:N0} vaults)");
        UiBulletText($"Lifetime Industry: {GameEngine.FormatCr(s.Wealth.LifetimeIndustryCr)}");
        UiBulletText($"Lifetime Sovereignty Tax: {GameEngine.FormatCr(s.Wealth.LifetimeConquestCr)}");
        UiBulletText($"Agent Standing: {s.AgentStanding:0.00} ({s.CompletedContractsCount} contracts)");
        ImGui.End();
    }

    private string? _miningPlannerShipId;
    private MineralType? _miningFilterMineral;

    private void DrawMiningGuideOverlay(GameState s, int width, int height, float scale)
    {
        BeginCenteredModal("MINING GUIDE & SHIP BUILD PLANNER", width, height, 0.84f, 0.84f);
        if (ImGui.Button("CLOSE")) _engine.SetOverlay(ActiveOverlay.None);
        ImGui.SameLine();
        UiTextDisabled("Smart planner for your next ship + exact ore & star system locations (click any system to engage Autopilot)");
        ImGui.Separator();

        // Precompute jump distances from current system to every system
        var distCache = new Dictionary<string, int>(GalaxyMap.Systems.Count);
        foreach (var sys in GalaxyMap.Systems)
            distCache[sys.Id] = sys.Id == s.CurrentSystemId ? 0 : GalaxyMap.FindRoute(s.CurrentSystemId, sys.Id).Count;

        if (ImGui.BeginTabBar("MiningGuideTabs"))
        {
            if (ImGui.BeginTabItem("NEXT SHIP PLANNER"))
            {
                // Auto-pick next unowned ship by price if none selected
                var buildableShips = GameCatalog.Ships.Where(sh => sh.MineralBuildCost.Count > 0).OrderBy(sh => sh.Price).ToList();
                var nextUnowned = buildableShips.FirstOrDefault(sh => !s.OwnedShipIds.Contains(sh.Id)) ?? buildableShips.LastOrDefault();
                if (_miningPlannerShipId == null || buildableShips.All(sh => sh.Id != _miningPlannerShipId))
                    _miningPlannerShipId = nextUnowned?.Id;

                var targetShip = buildableShips.FirstOrDefault(sh => sh.Id == _miningPlannerShipId) ?? nextUnowned;

                if (targetShip != null)
                {
                    UiTextColored(new Vector4(0.169f, 0.584f, 0.910f, 1f), "TARGET SHIP TO BUILD:");
                    ImGui.SameLine();
                    ImGui.SetNextItemWidth(320f * scale);
                    string preview = $"{targetShip.Name} ({targetShip.ShipClass})" + (s.OwnedShipIds.Contains(targetShip.Id) ? " [OWNED]" : " [NEXT]");
                    if (ImGui.BeginCombo("##PlannerShipCombo", preview))
                    {
                        foreach (var sh in buildableShips)
                        {
                            bool owned = s.OwnedShipIds.Contains(sh.Id);
                            string lbl = $"{sh.Name} ({sh.ShipClass}) - {GameEngine.FormatCr(sh.Price)}" + (owned ? " [OWNED]" : "");
                            if (ImGui.Selectable(lbl, sh.Id == targetShip.Id))
                                _miningPlannerShipId = sh.Id;
                        }
                        ImGui.EndCombo();
                    }
                    if (nextUnowned != null && targetShip.Id != nextUnowned.Id)
                    {
                        ImGui.SameLine();
                        if (OrangeSmallButton("AUTO-PICK NEXT UNOWNED"))
                            _miningPlannerShipId = nextUnowned.Id;
                    }

                    ImGui.Spacing();
                    double refineEff = 0.62 + (s.SkillLevels.GetValueOrDefault(SkillType.Reprocessing, 1) - 1) * 0.04;
                    UiTextDisabled($"Required minerals for {targetShip.Name} (your Reprocessing efficiency: {refineEff * 100:0}%):");
                    ImGui.Separator();

                    ImGui.BeginChild("ShipPlannerScroll", new Vector2(0, 0), ImGuiChildFlags.None);
                    bool allReady = true;
                    foreach (var kv in targetShip.MineralBuildCost)
                    {
                        var minInfo = ResourceCatalog.Mineral(kv.Key);
                        int need = kv.Value;
                        int have = s.HangarMinerals.GetValueOrDefault(kv.Key, 0);
                        int missing = Math.Max(0, need - have);
                        if (missing > 0) allReady = false;

                        float frac = need > 0 ? Math.Clamp(have / (float)need, 0f, 1f) : 1f;
                        ImGui.PushID((int)kv.Key);
                        UiTextColored(HexToVec4(minInfo.ColorHex), $"{minInfo.DisplayName}");
                        ImGui.SameLine(140f * scale);
                        ImGui.ProgressBar(frac, new Vector2(180f * scale, 16f * scale), $"{have:N0} / {need:N0}");
                        ImGui.SameLine();
                        if (missing == 0)
                        {
                            UiTextColored(new Vector4(0.133f, 0.773f, 0.369f, 1f), "READY");
                        }
                        else
                        {
                            UiTextColored(new Vector4(0.169f, 0.584f, 0.910f, 1f), $"NEED {missing:N0} MORE");
                            var bestOres = ResourceCatalog.Ores
                                .Where(o => o.RefineYieldPer100.TryGetValue(kv.Key, out int y) && y > 0)
                                .OrderByDescending(o => o.RefineYieldPer100[kv.Key])
                                .Take(2)
                                .ToList();

                            ImGui.Indent(16f * scale);
                            foreach (var ore in bestOres)
                            {
                                int yieldPer100 = ore.RefineYieldPer100[kv.Key];
                                double effectivePer100 = yieldPer100 * refineEff;
                                int estOreUnits = (int)Math.Ceiling((missing / Math.Max(1.0, effectivePer100)) * 100.0);

                                UiTextColored(HexToVec4(ore.ColorHex), $"Mine {ore.DisplayName}");
                                ImGui.SameLine();
                                UiTextDisabled($"({yieldPer100}/100 -> ~{estOreUnits:N0} ore units)");

                                var systems = GalaxyMap.Systems
                                    .Where(sys => sys.AvailableOres().Contains(ore.Type))
                                    .OrderBy(sys => distCache[sys.Id])
                                    .ThenByDescending(sys => sys.Security)
                                    .Take(5)
                                    .ToList();

                                ImGui.Indent(14f * scale);
                                bool firstBtn = true;
                                foreach (var sys in systems)
                                {
                                    if (!firstBtn) ImGui.SameLine();
                                    firstBtn = false;
                                    int jumps = distCache[sys.Id];
                                    string jumpTag = jumps == 0 ? "HERE" : $"{jumps}j";
                                    string btnLbl = $"{sys.Name} [{sys.Security:0.0}] ({jumpTag})##plan_{kv.Key}_{ore.Type}_{sys.Id}";
                                    if (jumps == 0)
                                    {
                                        ImGui.BeginDisabled();
                                        ImGui.SmallButton(btnLbl);
                                        ImGui.EndDisabled();
                                    }
                                    else if (ImGui.SmallButton(btnLbl))
                                    {
                                        _engine.SetAutopilotDestination(sys.Id);
                                    }
                                }
                                ImGui.Unindent(14f * scale);
                            }
                            ImGui.Unindent(16f * scale);
                        }
                        ImGui.Spacing();
                        ImGui.Separator();
                        ImGui.PopID();
                    }

                    if (allReady)
                    {
                        ImGui.Spacing();
                        UiTextColored(new Vector4(0.133f, 0.773f, 0.369f, 1f),
                            $"ALL MINERALS READY! Dock at a Starport -> Shipyard to manufacture {targetShip.Name}!");
                    }
                    ImGui.EndChild();
                }
                ImGui.EndTabItem();
            }

            if (ImGui.BeginTabItem("MINERAL -> ORE -> SYSTEMS"))
            {
                if (ImGui.SmallButton(_miningFilterMineral == null ? "[ALL]" : "ALL"))
                    _miningFilterMineral = null;
                foreach (var m in ResourceCatalog.Minerals)
                {
                    ImGui.SameLine();
                    bool sel = _miningFilterMineral == m.Type;
                    if (ImGui.SmallButton(sel ? $"[{m.DisplayName}]" : m.DisplayName))
                        _miningFilterMineral = m.Type;
                }
                ImGui.Separator();

                ImGui.BeginChild("MineralDirScroll", new Vector2(0, 0), ImGuiChildFlags.None);
                var minsToShow = _miningFilterMineral == null
                    ? ResourceCatalog.Minerals
                    : ResourceCatalog.Minerals.Where(m => m.Type == _miningFilterMineral.Value).ToList();

                foreach (var m in minsToShow)
                {
                    int stock = s.HangarMinerals.GetValueOrDefault(m.Type, 0);
                    UiTextColored(HexToVec4(m.ColorHex), $"{m.DisplayName}");
                    ImGui.SameLine();
                    UiTextDisabled($"Base {GameEngine.FormatCr(m.BasePrice)} | In Hangar: {stock:N0}");

                    var ores = ResourceCatalog.Ores
                        .Where(o => o.RefineYieldPer100.TryGetValue(m.Type, out int y) && y > 0)
                        .OrderByDescending(o => o.RefineYieldPer100[m.Type])
                        .ToList();

                    ImGui.Indent(14f * scale);
                    foreach (var ore in ores)
                    {
                        int yield100 = ore.RefineYieldPer100[m.Type];
                        UiTextColored(HexToVec4(ore.ColorHex), $"{ore.DisplayName}");
                        ImGui.SameLine();
                        UiTextDisabled($"(yields {yield100} {m.DisplayName} per 100 ore | Tier {ore.Tier})");

                        var systems = GalaxyMap.Systems
                            .Where(sys => sys.AvailableOres().Contains(ore.Type))
                            .OrderBy(sys => distCache[sys.Id])
                            .ThenByDescending(sys => sys.Security)
                            .ToList();

                        ImGui.Indent(14f * scale);
                        float wrapX = ImGui.GetWindowPos().X + ImGui.GetWindowSize().X - 24f * scale;
                        for (int i = 0; i < systems.Count; i++)
                        {
                            var sys = systems[i];
                            int jumps = distCache[sys.Id];
                            string jumpTag = jumps == 0 ? "HERE" : $"{jumps}j";
                            string btnLbl = $"{sys.Name} [{sys.Security:0.0}] ({jumpTag})##dir_{m.Type}_{ore.Type}_{sys.Id}";
                            if (jumps == 0)
                            {
                                ImGui.BeginDisabled();
                                ImGui.SmallButton(btnLbl);
                                ImGui.EndDisabled();
                            }
                            else if (ImGui.SmallButton(btnLbl))
                            {
                                _engine.SetAutopilotDestination(sys.Id);
                            }
                            if (i + 1 < systems.Count)
                            {
                                float lastX = ImGui.GetItemRectMax().X;
                                if (lastX + 160f * scale < wrapX) ImGui.SameLine();
                            }
                        }
                        ImGui.Unindent(14f * scale);
                    }
                    ImGui.Unindent(14f * scale);
                    ImGui.Spacing();
                    ImGui.Separator();
                }
                ImGui.EndChild();
                ImGui.EndTabItem();
            }

            ImGui.EndTabBar();
        }
        ImGui.End();
    }

    private int _portraitTexId = -1;
    private bool _portraitLoadAttempted;
    private string? _pendingDeleteProfileId;
    private int _selectedWingmanPreview = 0;
    private int _newProfilePortraitId = 0;

    private int EnsurePortraitTexture()
    {
        if (_portraitTexId > 0 || _portraitLoadAttempted) return _portraitTexId;
        _portraitLoadAttempted = true;
        try
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Assets", "portraits.jpg");
            if (!File.Exists(path)) path = Path.Combine(Environment.CurrentDirectory, "Assets", "portraits.jpg");
            if (!File.Exists(path)) return -1;
            using var bmp = new System.Drawing.Bitmap(path);
            var rect = new System.Drawing.Rectangle(0, 0, bmp.Width, bmp.Height);
            var data = bmp.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                int tex = OpenTK.Graphics.OpenGL4.GL.GenTexture();
                OpenTK.Graphics.OpenGL4.GL.BindTexture(OpenTK.Graphics.OpenGL4.TextureTarget.Texture2D, tex);
                OpenTK.Graphics.OpenGL4.GL.TexParameter(OpenTK.Graphics.OpenGL4.TextureTarget.Texture2D, OpenTK.Graphics.OpenGL4.TextureParameterName.TextureMinFilter, (int)OpenTK.Graphics.OpenGL4.TextureMinFilter.Linear);
                OpenTK.Graphics.OpenGL4.GL.TexParameter(OpenTK.Graphics.OpenGL4.TextureTarget.Texture2D, OpenTK.Graphics.OpenGL4.TextureParameterName.TextureMagFilter, (int)OpenTK.Graphics.OpenGL4.TextureMagFilter.Linear);
                OpenTK.Graphics.OpenGL4.GL.TexImage2D(OpenTK.Graphics.OpenGL4.TextureTarget.Texture2D, 0, OpenTK.Graphics.OpenGL4.PixelInternalFormat.Rgba, bmp.Width, bmp.Height, 0, OpenTK.Graphics.OpenGL4.PixelFormat.Bgra, OpenTK.Graphics.OpenGL4.PixelType.UnsignedByte, data.Scan0);
                _portraitTexId = tex;
            }
            finally { bmp.UnlockBits(data); }
        }
        catch { _portraitTexId = -1; }
        return _portraitTexId;
    }

    private void DrawPortraitTile(int portraitId, float size, bool selected, string btnId, Action onClick)
    {
        int tex = EnsurePortraitTexture();
        int idx = Math.Clamp(portraitId, 0, 7);
        int col = idx % 4;
        int row = idx / 4;
        var uv0 = new Vector2(col * 0.25f, row * 0.5f);
        var uv1 = new Vector2((col + 1) * 0.25f, (row + 1) * 0.5f);
        if (selected)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.000f, 0.471f, 0.831f, 1f));
            ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(0.169f, 0.584f, 0.910f, 1f));
            ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 2.5f);
        }
        bool clicked = tex > 0
            ? ImGui.ImageButton(btnId, new IntPtr(tex), new Vector2(size, size), uv0, uv1)
            : ImGui.Button($"{(idx < 4 ? $"M{idx + 1}" : $"F{idx - 3}")}##{btnId}", new Vector2(size, size));
        if (selected)
        {
            ImGui.PopStyleVar();
            ImGui.PopStyleColor(2);
        }
        if (clicked) onClick();
    }

    private void DrawSettingsOverlay(GameState s, int width, int height, float scale)
    {
        if (!_syncBuffersInit)
        {
            _syncUrlInput = s.Settings.SyncServerUrl ?? "";
            _syncProfileInput = string.IsNullOrWhiteSpace(s.Settings.SyncProfileId) ? "default" : s.Settings.SyncProfileId;
            _syncKeyInput = s.Settings.SyncKey ?? "";
            _syncBuffersInit = true;
        }

        BeginCenteredModal("VOIDFORGE — PC GRAPHICS & CLOUD SYNC SETTINGS", width, height, 0.78f, 0.62f);
        if (ImGui.Button("CLOSE")) { _syncBuffersInit = false; _engine.SetOverlay(ActiveOverlay.None); }
        ImGui.SameLine();

        bool hasServer = !string.IsNullOrWhiteSpace(s.Settings.SyncServerUrl);
        string saveBtnText = hasServer ? "SAVE & SYNC PROGRESS NOW##top_save_sync" : "SAVE PROGRESS NOW##top_save";
        if (GreenButton(saveBtnText))
        {
            _engine.SaveNow();
            if (hasServer)
            {
                _engine.SyncNow();
                _engine.ShowToast("Progress Saved & Cloud Sync Triggered!");
            }
            else
            {
                _engine.ShowToast("Progress Saved Locally!");
            }
        }
        ImGui.SameLine();
        if (ImGui.Button("PROFILES / LOGIN"))
        {
            _engine.SaveNow();
            if (hasServer) _engine.PushSyncOnExit();
            s.ActiveOverlay = ActiveOverlay.None;
            s.ShowLoginScreen = true;
        }
        ImGui.SameLine();
        if (ImGui.Button("EXIT TO DESKTOP"))
        {
            _engine.SaveNow();
            if (hasServer) _engine.PushSyncOnExit();
            ExitRequested?.Invoke();
        }
        ImGui.Separator();

        // === PILOT PORTRAIT & CONTRACT WINGMAN ===
        UiTextColored(new Vector4(0.169f, 0.584f, 0.910f, 1f), "PILOT PORTRAIT & CONTRACT WINGMAN");
        UiTextDisabled("Select your pilot portrait (0-3 Male, 4-7 Female):");
        float pSize = 44f * scale;
        for (int i = 0; i < 8; i++)
        {
            if (i > 0) ImGui.SameLine(0f, 6f * scale);
            int pid = i;
            DrawPortraitTile(pid, pSize, s.PlayerPortraitId == pid, $"p_port_{pid}", () => _engine.SetPlayerPortrait(pid));
        }
        ImGui.Spacing();
        UiTextDisabled("Contract Wingman (click a portrait to inspect matched skills & hire — 1 active max):");
        (string Name, string Gender, int PortraitId, string Role, string Bonus, SkillType BonusSkill)[] wmCandidates =
        {
            ("Kaelen Voss", "Male",   0, "Combat Specialist",     "+2 Gunnery & +15% Combat DPS",       SkillType.Gunnery),
            ("Dax Mercer",  "Male",   1, "Industrial Specialist", "+2 Mining & +18% Ore Yield",         SkillType.Mining),
            ("Sera Vance",  "Female", 4, "Tactical Specialist",   "+2 Drone Ops & +15% Shield/Tank",    SkillType.DroneOps),
            ("Nyla Corvus", "Female", 5, "Recon Specialist",      "+2 Exploration & +20% Bounty Payout", SkillType.Exploration)
        };
        for (int ci = 0; ci < wmCandidates.Length; ci++)
        {
            if (ci > 0) ImGui.SameLine(0f, 8f * scale);
            int capIdx = ci;
            bool isSel = _selectedWingmanPreview == capIdx;
            DrawPortraitTile(wmCandidates[ci].PortraitId, pSize, isSel, $"wm_cand_{capIdx}", () => _selectedWingmanPreview = capIdx);
        }
        var selWm = wmCandidates[Math.Clamp(_selectedWingmanPreview, 0, wmCandidates.Length - 1)];
        bool isCurrentActive = s.WingmanHired && string.Equals(s.WingmanName, selWm.Name, StringComparison.OrdinalIgnoreCase);
        int baseSkillLv = s.SkillLevels.GetValueOrDefault(selWm.BonusSkill);
        int matchedSkillLv = baseSkillLv + 2;
        int cutPct = (int)Math.Round((s.WingmanHired ? s.WingmanCutRate : 0.08) * 100.0);
        ImGui.Spacing();
        UiTextColored(isCurrentActive ? new Vector4(0.133f, 0.773f, 0.369f, 1f) : new Vector4(0.95f, 0.95f, 0.97f, 1f),
            $"{selWm.Name} ({selWm.Gender}) — {selWm.Role}{(isCurrentActive ? $"  [ACTIVE • Rank {s.WingmanLoyaltyRank}/10]" : "")}");
        UiTextDisabled($"Skills: Matches yours + {selWm.BonusSkill} Lv {matchedSkillLv} (yours: Lv {baseSkillLv})  |  Bonus: {selWm.Bonus}");
        UiTextDisabled($"Contract Cut: {cutPct}% of run profit (paid on dock)  |  Long-term Loyalty scales up to Rank 10");
        if (!isCurrentActive)
        {
            if (GreenButton($"{(s.WingmanHired ? "SWITCH CONTRACT TO" : "HIRE")} {selWm.Name.ToUpperInvariant()}##wm_hire_sel"))
                _engine.HireWingmanById(_selectedWingmanPreview);
        }
        else
        {
            UiTextColored(new Vector4(0.133f, 0.773f, 0.369f, 1f), $"Runs: {s.WingmanRunsCompleted}  |  Total Paid: {GameEngine.FormatCr(s.WingmanTotalPaidCr)}");
            ImGui.SameLine(0f, 12f * scale);
            if (DangerSmallButton("END CONTRACT##wm_dismiss")) _engine.DismissWingman();
        }
        ImGui.Separator();
        if (s.ConqueredSystems.ContainsKey("apex_throne"))
        {
            ImGui.SameLine();
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.68f, 0.48f, 0.05f, 0.95f));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.92f, 0.70f, 0.12f, 1f));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(1.00f, 0.84f, 0.25f, 1f));
            ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.06f, 0.06f, 0.08f, 1f));
            if (ImGui.Button("★ LEGACY##settings_legacy"))
            {
                _syncBuffersInit = false;
                _engine.SetOverlay(ActiveOverlay.Victory);
            }
            ImGui.PopStyleColor(4);
        }
        ImGui.Separator();

        if (ImGui.BeginTable("##SettingsCols", 2, ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.SizingStretchSame))
        {
            ImGui.TableNextRow();
            ImGui.TableSetColumnIndex(0);
            ImGui.PushItemWidth(-190f * scale);

            UiTextColored(new Vector4(0.000f, 0.471f, 0.831f, 1f), "DISPLAY & GRAPHICS (4K / OPENGL 4.6)");
            if (OrangeButton(s.Settings.Fullscreen ? "SWITCH TO WINDOWED [F11]" : "SWITCH TO TRUE FULLSCREEN [F11]"))
                ToggleFullscreenRequested?.Invoke();
            ImGui.SameLine();
            bool adaptive = s.Settings.AdaptivePerformance;
            if (ImGui.Checkbox("Adaptive FPS (30+)", ref adaptive))
            {
                s.Settings.AdaptivePerformance = adaptive;
                _engine.SaveSettings();
            }

            int renderScalePct = Math.Clamp((int)MathF.Round(s.Settings.RenderScale * 100f), 50, 100);
            if (ImGui.SliderInt("3D Render Resolution", ref renderScalePct, 50, 100, "%d%%"))
            {
                s.Settings.RenderScale = renderScalePct / 100f;
                _engine.SaveSettings();
            }
            int edgeSharpPct = Math.Clamp((int)MathF.Round(s.Settings.EdgeSharpening * 100f), 0, 100);
            if (ImGui.SliderInt("Edge Sharpening", ref edgeSharpPct, 0, 100, "%d%%"))
            {
                s.Settings.EdgeSharpening = edgeSharpPct / 100f;
                _engine.SaveSettings();
            }
            int msaa = s.Settings.MsaaSamples;
            if (ImGui.SliderInt("MSAA Samples (restart)", ref msaa, 1, 8))
            {
                s.Settings.MsaaSamples = msaa;
                _engine.SaveSettings();
            }
            bool autoMine = s.Settings.AutoMineNext;
            if (ImGui.Checkbox("Auto-Mine Next Rock", ref autoMine)) { s.Settings.AutoMineNext = autoMine; _engine.SaveSettings(); }

            ImGui.Spacing();
            ImGui.Separator();
            UiTextColored(new Vector4(0.953f, 0.502f, 0.125f, 1f), "POST-PROCESSING PIPELINE (ACES + 9 FX)");
            string[] ppPresets = { "OFF", "LOW", "MED", "HIGH", "ULTRA" };
            for (int qi = 0; qi < ppPresets.Length; qi++)
            {
                if (qi > 0) ImGui.SameLine(0f, 4f * scale);
                bool activeQ = s.Settings.PostProcessQuality == qi;
                if (activeQ) ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.953f, 0.502f, 0.125f, 1f));
                if (ImGui.SmallButton($"{ppPresets[qi]}##pp_q_{qi}"))
                {
                    s.Settings.ApplyPostProcessPreset(qi);
                    _engine.SaveSettings();
                }
                if (activeQ) ImGui.PopStyleColor();
            }

            void DrawPpRow(string label, string id, ref bool enabled, ref float intensity, float minV = 0f, float maxV = 1f)
            {
                bool en = enabled;
                if (ImGui.Checkbox($"##pp_en_{id}", ref en)) { enabled = en; _engine.SaveSettings(); }
                ImGui.SameLine();
                float val = intensity;
                ImGui.BeginDisabled(!enabled || s.Settings.PostProcessQuality == 0);
                if (ImGui.SliderFloat($"{label}##pp_sl_{id}", ref val, minV, maxV, "%.2f"))
                {
                    intensity = val;
                    _engine.SaveSettings();
                }
                ImGui.EndDisabled();
            }

            bool bEn = s.Settings.BloomEnabled; float bIn = s.Settings.BloomIntensity;
            DrawPpRow("Bloom", "bloom", ref bEn, ref bIn, 0f, 1.8f);
            s.Settings.BloomEnabled = bEn; s.Settings.BloomIntensity = bIn;

            bool caEn = s.Settings.ChromaticAberrationEnabled; float caIn = s.Settings.ChromaticAberrationIntensity;
            DrawPpRow("Chromatic Aberration", "ca", ref caEn, ref caIn);
            s.Settings.ChromaticAberrationEnabled = caEn; s.Settings.ChromaticAberrationIntensity = caIn;

            bool vgEn = s.Settings.VignetteEnabled; float vgIn = s.Settings.VignetteIntensity;
            DrawPpRow("Vignette", "vig", ref vgEn, ref vgIn);
            s.Settings.VignetteEnabled = vgEn; s.Settings.VignetteIntensity = vgIn;

            bool fgEn = s.Settings.FilmGrainEnabled; float fgIn = s.Settings.FilmGrainIntensity;
            DrawPpRow("Film Grain", "grain", ref fgEn, ref fgIn);
            s.Settings.FilmGrainEnabled = fgEn; s.Settings.FilmGrainIntensity = fgIn;

            bool cgEn = s.Settings.ColorGradingEnabled; float cgIn = s.Settings.ColorGradingIntensity;
            DrawPpRow("Color Grading", "cg", ref cgEn, ref cgIn);
            s.Settings.ColorGradingEnabled = cgEn; s.Settings.ColorGradingIntensity = cgIn;

            if (s.Settings.ColorGradingEnabled && s.Settings.PostProcessQuality > 0)
            {
                string[] cgNames = { "Voidforge Cinematic", "Deep Space Cold", "Solar Amber", "Neon Synth", "Neutral (ACES)" };
                int cgPreset = Math.Clamp(s.Settings.ColorGradingPreset, 0, cgNames.Length - 1);
                if (ImGui.Combo("Color Palette##pp_cg_preset", ref cgPreset, cgNames, cgNames.Length))
                {
                    s.Settings.ColorGradingPreset = cgPreset;
                    _engine.SaveSettings();
                }
            }

            bool ssaoEn = s.Settings.SsaoEnabled; float ssaoIn = s.Settings.SsaoIntensity;
            DrawPpRow("SSAO (Contact Shadows)", "ssao", ref ssaoEn, ref ssaoIn);
            s.Settings.SsaoEnabled = ssaoEn; s.Settings.SsaoIntensity = ssaoIn;

            bool lfEn = s.Settings.LensFlareEnabled; float lfIn = s.Settings.LensFlareIntensity;
            DrawPpRow("Lens Flare", "lf", ref lfEn, ref lfIn);
            s.Settings.LensFlareEnabled = lfEn; s.Settings.LensFlareIntensity = lfIn;

            bool dofEn = s.Settings.DepthOfFieldEnabled; float dofIn = s.Settings.DepthOfFieldIntensity;
            DrawPpRow("Depth of Field", "dof", ref dofEn, ref dofIn);
            s.Settings.DepthOfFieldEnabled = dofEn; s.Settings.DepthOfFieldIntensity = dofIn;

            bool grEn = s.Settings.GodRaysEnabled; float grIn = s.Settings.GodRaysIntensity;
            DrawPpRow("God Rays", "gr", ref grEn, ref grIn);
            s.Settings.GodRaysEnabled = grEn; s.Settings.GodRaysIntensity = grIn;

            ImGui.Spacing();
            ImGui.Separator();
            UiTextColored(new Vector4(0.000f, 0.471f, 0.831f, 1f), "AUDIO & AMBIENT MUSIC");
            bool musicEnabled = s.Settings.AmbientMusicEnabled;
            if (ImGui.Checkbox("Ambient Space Music (Shuffled)", ref musicEnabled))
            {
                s.Settings.AmbientMusicEnabled = musicEnabled;
                _engine.SaveSettings();
            }
            int musicPct = Math.Clamp((int)MathF.Round(s.Settings.AmbientMusicVolume * 100f), 0, 100);
            if (ImGui.SliderInt("Music Volume", ref musicPct, 0, 100, "%d%%"))
            {
                s.Settings.AmbientMusicVolume = musicPct / 100f;
                _engine.SaveSettings();
            }
            bool sfxEnabled = s.Settings.SfxEnabled;
            if (ImGui.Checkbox("Distant Vacuum Ship & Weapon SFX", ref sfxEnabled))
            {
                s.Settings.SfxEnabled = sfxEnabled;
                _engine.SaveSettings();
            }
            int sfxPct = Math.Clamp((int)MathF.Round(s.Settings.SfxVolume * 100f), 0, 100);
            if (ImGui.SliderInt("SFX Volume", ref sfxPct, 0, 100, "%d%%"))
            {
                s.Settings.SfxVolume = sfxPct / 100f;
                _engine.SaveSettings();
            }
            bool chatSoundEnabled = s.Settings.ChatSoundEnabled;
            if (ImGui.Checkbox("Local Chat Notification Sound", ref chatSoundEnabled))
            {
                s.Settings.ChatSoundEnabled = chatSoundEnabled;
                _engine.SaveSettings();
            }

            ImGui.Spacing();
            ImGui.Separator();
            UiTextColored(new Vector4(0.000f, 0.471f, 0.831f, 1f), "GAMEPLAY MODE & RISK SIMULATION");

            var currentMode = s.GameplayMode;
            if (ImGui.RadioButton("Easy — AFK-Friendly (1.5x Income, Zero Ship Loss)", currentMode == GameplayMode.Easy))
                _engine.SetGameplayMode(GameplayMode.Easy);
            if (ImGui.RadioButton("Normal — Standard Risk (1.0x Economy & Hazards)", currentMode == GameplayMode.Normal))
                _engine.SetGameplayMode(GameplayMode.Normal);
            if (ImGui.RadioButton("Hard — Constrained (0.6x Income, 1.5x Cost)", currentMode == GameplayMode.Hard))
                _engine.SetGameplayMode(GameplayMode.Hard);
            if (ImGui.RadioButton("Survivor — Severe (0.35x Income, 2.0x Cost)", currentMode == GameplayMode.Survivor))
                _engine.SetGameplayMode(GameplayMode.Survivor);

            float orbitKm = s.Settings.OrbitRangeKm;
            if (ImGui.SliderFloat("Default Orbit Range (km)", ref orbitKm, 5f, 60f, "%.0f km")) { _engine.SetOrbitRange(orbitKm); }

            ImGui.PopItemWidth();

            // ── RIGHT COLUMN: CLOUD SYNC, UPDATES & PROFILE ──
            ImGui.TableSetColumnIndex(1);
            ImGui.PushItemWidth(-155f * scale);

            UiTextColored(new Vector4(0.22f, 0.74f, 0.97f, 1f), "XSERVER CLOUD SAVE SYNC");
            UiTextDisabled("Sync credits, ships, cargo, skills & sectors with PC/Android.");
            ImGui.InputTextWithHint("Server URL", "voidforge.local:8799", ref _syncUrlInput, 256);
            ImGui.InputTextWithHint("Profile ID", "default", ref _syncProfileInput, 48);
            ImGui.InputTextWithHint("Sync Key (optional)", "optional shared key", ref _syncKeyInput, 128, ImGuiInputTextFlags.Password);
            bool autoSync = s.Settings.AutoSyncEnabled;
            if (ImGui.Checkbox("Auto-sync on startup, progression & exit", ref autoSync))
            {
                _engine.UpdateSyncSettings(_syncUrlInput, _syncProfileInput, _syncKeyInput, autoSync);
            }
            UiTextColored(s.IsSyncing ? new Vector4(0.169f, 0.584f, 0.910f, 1f) : new Vector4(0.22f, 0.74f, 0.97f, 1f),
                $"Status: {s.SyncStatusText}  |  Rev #{s.SyncRevision}");

            if (OrangeSmallButton("SAVE CONFIG"))
                _engine.UpdateSyncSettings(_syncUrlInput, _syncProfileInput, _syncKeyInput, autoSync);
            ImGui.SameLine();
            if (ImGui.SmallButton("TEST"))
            {
                _engine.UpdateSyncSettings(_syncUrlInput, _syncProfileInput, _syncKeyInput, autoSync);
                _engine.TestSyncServer();
            }
            ImGui.SameLine();
            if (OrangeSmallButton("SYNC NOW"))
            {
                _engine.UpdateSyncSettings(_syncUrlInput, _syncProfileInput, _syncKeyInput, autoSync);
                _engine.SyncNow();
            }
            ImGui.SameLine();
            if (ImGui.SmallButton("UPLOAD"))
            {
                _engine.UpdateSyncSettings(_syncUrlInput, _syncProfileInput, _syncKeyInput, autoSync);
                _engine.ForceUploadToServer();
            }
            ImGui.SameLine();
            if (ImGui.SmallButton("DOWNLOAD"))
            {
                _engine.UpdateSyncSettings(_syncUrlInput, _syncProfileInput, _syncKeyInput, autoSync);
                _engine.ForceDownloadFromServer();
            }

            ImGui.Spacing();
            ImGui.Separator();
            if (!_gjInputsLoaded)
            {
                _gjUserInput = s.Settings.GameJoltUsername ?? "";
                _gjTokenInput = s.Settings.GameJoltToken ?? "";
                _gjKeyInput = s.Settings.GameJoltPrivateKey ?? "";
                _gjInputsLoaded = true;
            }
            UiTextColored(new Vector4(0.953f, 0.502f, 0.125f, 1f), $"GAME JOLT TROPHIES (GAME #{TrophyCatalog.GameJoltGameId})");
            UiTextDisabled("Sign in with your Game Jolt username & profile Game Token.");
            ImGui.InputTextWithHint("GJ Username", "Your Game Jolt username", ref _gjUserInput, 128);
            ImGui.InputTextWithHint("Game Token", "Profile -> Game Token", ref _gjTokenInput, 128, ImGuiInputTextFlags.Password);
            UiTextColored(s.GameJoltConnected ? new Vector4(0.133f, 0.773f, 0.369f, 1f) : new Vector4(0.631f, 0.631f, 0.667f, 1f),
                $"Game Jolt: {s.GameJoltStatusText}");
            if (OrangeSmallButton("SIGN IN"))
                _engine.SignInGameJolt(_gjUserInput, _gjTokenInput, "");
            ImGui.SameLine();
            if (ImGui.SmallButton("SIGN OUT"))
                _engine.SignOutGameJolt();
            ImGui.SameLine();
            if (ImGui.SmallButton("VIEW TROPHIES"))
                _engine.SetOverlay(ActiveOverlay.Trophies);

            ImGui.Spacing();
            ImGui.Separator();
            var upd = _updater.Status;
            UiTextColored(new Vector4(0.000f, 0.471f, 0.831f, 1f), $"GAME UPDATES (GITHUB RELEASES — v{upd.CurrentVersion})");
            UiTextWrapped(upd.StatusText);
            if (upd.IsChecking || upd.IsDownloading)
            {
                UiTextColored(new Vector4(0.30f, 0.85f, 1.0f, 1f), upd.IsDownloading ? "Downloading & preparing update..." : "Checking GitHub...");
            }
            else
            {
                if (ImGui.SmallButton("CHECK FOR UPDATES"))
                    _ = _updater.CheckForUpdateAsync(silent: false);
                if (upd.UpdateAvailable)
                {
                    ImGui.SameLine();
                    if (OrangeSmallButton($"INSTALL v{upd.LatestVersion}"))
                    {
                        bool hasSrv = !string.IsNullOrWhiteSpace(s.Settings.SyncServerUrl);
                        _ = _updater.DownloadAndInstallAsync(
                            saveAndSyncBeforeExit: () =>
                            {
                                _engine.SaveNow();
                                if (hasSrv) _engine.PushSyncOnExit();
                            },
                            requestExit: () => ExitRequested?.Invoke()
                        );
                    }
                }
            }

            ImGui.Spacing();
            ImGui.Separator();
            UiTextColored(new Vector4(0.65f, 0.72f, 0.82f, 1f), $"LOCAL SAVE PROFILE: {s.Settings.SyncProfileId}");
            UiTextDisabled(SaveManager.GetSavePath(s.Settings.SyncProfileId));

            ImGui.PopItemWidth();
            ImGui.EndTable();
        }
        ImGui.End();
    }

    private void DrawOfflineSummaryModal(OfflineProgressSummary sum, int width, int height, float scale)
    {
        BeginCenteredModal("OFFLINE OPERATIONS REPORT", width, height, 0.44f, 0.48f);
        UiTextColored(new Vector4(0.169f, 0.584f, 0.910f, 1f), $"Elapsed Time Away: {GameEngine.FormatDuration(sum.ElapsedSeconds)}");
        ImGui.Separator();
        if (!string.IsNullOrEmpty(sum.MinedOreSummary)) UiBulletText($"AFK Mined: {sum.MinedOreSummary}");
        if (sum.RatsRepelled > 0) UiBulletText($"Drones Repelled {sum.RatsRepelled} Pirate(s) (+{GameEngine.FormatCr(sum.RatBountiesCr)})");
        if (sum.MoonOreUnits > 0) UiBulletText($"Moon Extractors Harvested: {sum.MoonOreUnits:N0} units");
        if (sum.JobsCompleted > 0) UiBulletText($"Manufacturing Jobs Completed: {sum.JobsCompleted}");
        if (sum.SovTaxCr > 0) UiBulletText($"Sovereignty Tax Collected: {GameEngine.FormatCr(sum.SovTaxCr)}");
        foreach (var sk in sum.SkillsCompleted) UiBulletText($"Skill Completed: {sk}");
        if (sum.RetreatedToCitadel) UiTextColored(new Vector4(0.96f, 0.35f, 0.35f, 1f), sum.RetreatReason ?? "Retreated to Starport.");
        ImGui.Spacing();
        if (OrangeButton("ACKNOWLEDGE")) _engine.DismissOfflineSummary();
        ImGui.End();
    }

    private void DrawLoginScreen(GameState s, int width, int height, float scale)
    {
        if (!_loginSyncBuffersInit)
        {
            _syncUrlInput = s.Settings.SyncServerUrl ?? "";
            _syncProfileInput = s.Settings.SyncProfileId ?? "default";
            _syncKeyInput = s.Settings.SyncKey ?? "";
            _loginSyncBuffersInit = true;
        }

        // 1. Full-screen atmospheric scrim over the live 3D space scene
        var bgDl = ImGui.GetBackgroundDrawList();
        bgDl.AddRectFilled(Vector2.Zero, new Vector2(width, height), 0x9E06080D);

        // Subtle animated radial ambient glow behind the login card
        var screenCenter = new Vector2(width * 0.5f, height * 0.5f);
        float glowPulse = 0.85f + 0.15f * MathF.Sin(_hudTime * 1.4f);
        bgDl.AddCircleFilled(screenCenter, MathF.Min(width, height) * 0.42f,
            ImGui.ColorConvertFloat4ToU32(new Vector4(0.000f, 0.471f, 0.831f, 0.055f * glowPulse)), 48);

        // 2. Centered Glassmorphic Login Card (auto-sized height so nothing is ever clipped)
        float cardW = Math.Clamp(680f * scale, 520f, width - 40f);
        ImGui.SetNextWindowPos(new Vector2(width * 0.5f, height * 0.5f), ImGuiCond.Always, new Vector2(0.5f, 0.5f));
        ImGui.SetNextWindowSizeConstraints(new Vector2(cardW, 0f), new Vector2(cardW, height - 40f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 14f * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(24f * scale, 22f * scale));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1.0f);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0.094f, 0.094f, 0.094f, 0.88f));
        ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(0.000f, 0.471f, 0.831f, 1.00f));

        ImGui.Begin("##VoidforgeLoginCard",
            ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoMove |
            ImGuiWindowFlags.NoCollapse);

        var dl = ImGui.GetWindowDrawList();
        var winMin = ImGui.GetWindowPos();
        var winMax = winMin + ImGui.GetWindowSize();

        // Top luminous orange accent bar & corner HUD brackets
        dl.AddRectFilledMultiColor(
            new Vector2(winMin.X + 24f * scale, winMin.Y + 1f),
            new Vector2(winMin.X + cardW * 0.5f, winMin.Y + 3.2f * scale),
            0x002080F3, 0xFFD47800, 0xFFD47800, 0x002080F3);
        dl.AddRectFilledMultiColor(
            new Vector2(winMin.X + cardW * 0.5f, winMin.Y + 1f),
            new Vector2(winMax.X - 24f * scale, winMin.Y + 3.2f * scale),
            0xFFD47800, 0x002080F3, 0x002080F3, 0xFFD47800);

        // Hero Title (centered, large custom-drawn)
        float innerW = ImGui.GetContentRegionAvail().X;
        string title = "V O I D F O R G E";
        float titleFontSz = ImGui.GetFontSize() * 1.85f;
        var titleSz = ImGui.GetFont().CalcTextSizeA(titleFontSz, float.MaxValue, 0f, title);
        var titlePos = new Vector2(winMin.X + (cardW - titleSz.X) * 0.5f, ImGui.GetCursorScreenPos().Y + 2f * scale);
        // Subtle glow shadow behind title
        dl.AddText(ImGui.GetFont(), titleFontSz, titlePos + new Vector2(0f, 1.5f * scale), 0x44D47800, title);
        dl.AddText(ImGui.GetFont(), titleFontSz, titlePos, 0xFFD47800, title);
        ImGui.Dummy(new Vector2(innerW, titleSz.Y + 8f * scale));

        // Login Bonus Callout Banner
        var bonusMin = ImGui.GetCursorScreenPos();
        float bonusH = 54f * scale;
        dl.AddRectFilled(bonusMin, new Vector2(bonusMin.X + innerW, bonusMin.Y + bonusH), 0xDD0E1D2D, 8f * scale);
        dl.AddRect(bonusMin, new Vector2(bonusMin.X + innerW, bonusMin.Y + bonusH), 0xFFD47800, 8f * scale, ImDrawFlags.None, 1.0f);
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + 7f * scale);
        ImGui.Indent(12f * scale);
        UiTextColored(new Vector4(0.45f, 0.88f, 1.0f, 1f), "★ LOGIN BONUS: +5.00M CR ON FIRST LOGIN + INSURED STARTER SHIPS!");
        UiTextColored(new Vector4(0.82f, 0.88f, 0.96f, 1f), "Consecutive Daily Login: +1M CR Day 2, +2M Day 3, growing +1M CR each day!");
        ImGui.Unindent(12f * scale);
        ImGui.SetCursorScreenPos(new Vector2(bonusMin.X, bonusMin.Y + bonusH + 10f * scale));

        // Subtitle
        string sub = "DEEP SPACE SANDBOX";
        var subSz = ImGui.CalcTextSize(sub);
        ImGui.SetCursorPosX((cardW - subSz.X) * 0.5f);
        UiTextColored(new Vector4(0.63f, 0.65f, 0.72f, 0.90f), sub);

        ImGui.Spacing();

        // Active Pilot Telemetry Strip (Bento pill)
        string activeSummary = $"{s.ActiveShip.Name}  •  {GameEngine.FormatCr(s.Credits)}  •  {s.CurrentSystem.Name}";
        var sumSz = ImGui.CalcTextSize(activeSummary);
        var pillMin = ImGui.GetCursorScreenPos();
        float pillH = 28f * scale;
        dl.AddRectFilled(pillMin, new Vector2(pillMin.X + innerW, pillMin.Y + pillH), 0xCC1A1A20, 8f * scale);
        dl.AddRect(pillMin, new Vector2(pillMin.X + innerW, pillMin.Y + pillH), 0xFF2C2C36, 8f * scale, ImDrawFlags.None, 1f);
        dl.AddText(new Vector2(pillMin.X + (innerW - sumSz.X) * 0.5f, pillMin.Y + (pillH - sumSz.Y) * 0.5f), 0xFFF4F4F5, activeSummary);
        ImGui.Dummy(new Vector2(innerW, pillH + 6f * scale));

        // Gameplay Mode Selector (4 sleek segmented buttons)
        var modes = new (GameplayMode Mode, string Label, string Tip)[]
        {
            (GameplayMode.Easy,     "EASY",     "AFK-safe protection, relaxed combat, free ship recovery."),
            (GameplayMode.Normal,   "NORMAL",   "Balanced Voidforge experience with standard insurance."),
            (GameplayMode.Hard,     "HARD",     "Tougher hostiles, higher stakes, richer bounties."),
            (GameplayMode.Survivor, "SURVIVOR", "Hardcore deep-space survival. Uninsured hull loss is permanent.")
        };
        float gap = 6f * scale;
        float modeBtnW = (innerW - gap * 3f) / 4f;
        float modeBtnH = 30f * scale;
        for (int i = 0; i < modes.Length; i++)
        {
            if (i > 0) ImGui.SameLine(0f, gap);
            var (mode, label, tip) = modes[i];
            bool active = s.GameplayMode == mode;
            ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 8f * scale);
            ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 1f);
            ImGui.PushStyleColor(ImGuiCol.Button, active ? new Vector4(0.055f, 0.141f, 0.220f, 1f) : new Vector4(0.102f, 0.102f, 0.118f, 1f));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, active ? new Vector4(0.085f, 0.210f, 0.320f, 1f) : new Vector4(0.145f, 0.145f, 0.165f, 1f));
            ImGui.PushStyleColor(ImGuiCol.Border, active ? new Vector4(0.000f, 0.471f, 0.831f, 1f) : new Vector4(0.173f, 0.173f, 0.200f, 1f));
            ImGui.PushStyleColor(ImGuiCol.Text, active ? new Vector4(0.169f, 0.584f, 0.910f, 1f) : new Vector4(0.63f, 0.63f, 0.67f, 1f));
            if (ImGui.Button($"{label}##lmode_{i}", new Vector2(modeBtnW, modeBtnH)))
            {
                _engine.SetGameplayMode(mode);
            }
            if (ImGui.IsItemHovered()) UiTooltip(tip);
            ImGui.PopStyleColor(4);
            ImGui.PopStyleVar(2);
        }

        ImGui.Dummy(new Vector2(0f, 6f * scale));

        // Primary Hero CTA — Full-width Orange CONTINUE PILOT button
        var profiles = _engine.GetLocalProfiles();
        bool hasAnyProfile = profiles.Count > 0;
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 9f * scale);
        ImGui.PushStyleColor(ImGuiCol.Button, hasAnyProfile ? new Vector4(0.000f, 0.471f, 0.831f, 1f) : new Vector4(0.22f, 0.22f, 0.25f, 1f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, hasAnyProfile ? new Vector4(0.169f, 0.584f, 0.910f, 1f) : new Vector4(0.26f, 0.26f, 0.30f, 1f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, hasAnyProfile ? new Vector4(0.000f, 0.380f, 0.690f, 1f) : new Vector4(0.20f, 0.20f, 0.23f, 1f));
        ImGui.PushStyleColor(ImGuiCol.Text, hasAnyProfile ? new Vector4(0.98f, 0.98f, 0.99f, 1f) : new Vector4(0.55f, 0.55f, 0.60f, 1f));
        if (ImGui.Button(hasAnyProfile ? "CONTINUE PILOT##lcontinue" : "CREATE A PILOT BELOW##lcontinue", new Vector2(innerW, 42f * scale)) && hasAnyProfile)
        {
            _engine.LaunchFromLoginScreen();
        }
        ImGui.PopStyleColor(4);
        ImGui.PopStyleVar();

        ImGui.Dummy(new Vector2(0f, 8f * scale));

        // Local Pilot Saves Bento Card
        UiTextColored(new Vector4(0.63f, 0.65f, 0.72f, 0.90f), "PILOT PROFILES");
        ImGui.PushStyleColor(ImGuiCol.ChildBg, new Vector4(0.102f, 0.102f, 0.118f, 0.95f));
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 10f * scale);
        ImGui.BeginChild("##LoginProfilesBox", new Vector2(innerW, 118f * scale), ImGuiChildFlags.Borders);
        if (profiles.Count == 0)
        {
            UiTextDisabled("No pilot profiles yet. Enter a callsign below to create one.");
        }
        foreach (var prof in profiles)
        {
            bool isActive = string.Equals(prof.ProfileId, s.Settings.SyncProfileId, StringComparison.OrdinalIgnoreCase);
            string shipName = GameCatalog.ShipById.TryGetValue(prof.ActiveShipId, out var sd) ? sd.Name : prof.ActiveShipId;
            string sysName = GalaxyMap.SystemById.TryGetValue(prof.CurrentSystemId, out var sys) ? sys.Name : prof.CurrentSystemId;
            if (isActive)
            {
                DrawPortraitTile(s.PlayerPortraitId, 24f * scale, true, $"lp_port_{prof.ProfileId}", () => { });
                if (s.WingmanHired)
                {
                    ImGui.SameLine(0f, 4f * scale);
                    DrawPortraitTile(s.WingmanPortraitId, 24f * scale, false, $"lp_wm_{prof.ProfileId}", () => { });
                }
                ImGui.SameLine(0f, 6f * scale);
            }
            UiTextColored(isActive ? new Vector4(0.20f, 0.90f, 0.48f, 1f) : new Vector4(0.95f, 0.95f, 0.96f, 1f),
                $"{(isActive ? "★ " : "• ")}{prof.ProfileId}");
            ImGui.SameLine();
            UiTextDisabled($"{shipName} • {sysName} • {GameEngine.FormatCr(prof.Credits)}");
            ImGui.SameLine(Math.Max(ImGui.GetCursorPosX() + 8f * scale, ImGui.GetContentRegionAvail().X + ImGui.GetCursorPosX() - 114f * scale));
            if (OrangeSmallButton(isActive ? $"PLAY##lp_{prof.ProfileId}" : $"LOAD##lp_{prof.ProfileId}"))
            {
                if (isActive) _engine.LaunchFromLoginScreen();
                else _engine.SelectAndLoadProfile(prof.ProfileId);
            }
            ImGui.SameLine();
            if (DangerSmallButton($"DEL##del_{prof.ProfileId}"))
            {
                _pendingDeleteProfileId = prof.ProfileId;
            }
            ImGui.Separator();
        }
        ImGui.EndChild();
        ImGui.PopStyleVar();
        ImGui.PopStyleColor();

        if (!string.IsNullOrEmpty(_pendingDeleteProfileId))
        {
            ImGui.Spacing();
            ImGui.PushStyleColor(ImGuiCol.ChildBg, new Vector4(0.20f, 0.06f, 0.06f, 0.96f));
            ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(0.937f, 0.267f, 0.267f, 0.90f));
            ImGui.BeginChild("##confirm_del_prof", new Vector2(innerW, 68f * scale), ImGuiChildFlags.Borders);
            UiTextColored(new Vector4(0.937f, 0.267f, 0.267f, 1f), $"ARE YOU SURE YOU WANT TO DELETE PILOT \"{_pendingDeleteProfileId}\"?");
            UiTextDisabled("This permanently deletes the local save file and cannot be undone.");
            if (ImGui.Button("Cancel##cancel_del_prof", new Vector2(100f * scale, 0f)))
            {
                _pendingDeleteProfileId = null;
            }
            ImGui.SameLine(0f, 10f * scale);
            if (DangerSmallButton("YES, DELETE PILOT##confirm_del_prof_yes"))
            {
                _engine.DeleteProfile(_pendingDeleteProfileId);
                _pendingDeleteProfileId = null;
            }
            ImGui.EndChild();
            ImGui.PopStyleColor(2);
        }

        // Inline Create New Pilot Save (with portrait picker!)
        UiTextDisabled("Choose portrait for new pilot:");
        for (int pi = 0; pi < 8; pi++)
        {
            if (pi > 0) ImGui.SameLine(0f, 5f * scale);
            int capPi = pi;
            DrawPortraitTile(capPi, 30f * scale, _newProfilePortraitId == capPi, $"new_prof_port_{capPi}", () => _newProfilePortraitId = capPi);
        }
        ImGui.Spacing();
        float newBtnW = 132f * scale;
        ImGui.SetNextItemWidth(innerW - newBtnW - 8f * scale);
        ImGui.InputTextWithHint("##newprof", "New pilot callsign...", ref _newProfileName, 32);
        ImGui.SameLine(0f, 8f * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 8f * scale);
        if (ImGui.Button("+ NEW PILOT##lnew", new Vector2(newBtnW, 0f)))
        {
            if (!string.IsNullOrWhiteSpace(_newProfileName))
            {
                _engine.CreateNewProfile(_newProfileName);
                _engine.SetPlayerPortrait(_newProfilePortraitId);
                _newProfileName = "";
            }
        }
        ImGui.PopStyleVar();

        ImGui.Dummy(new Vector2(0f, 6f * scale));

        // Collapsible xServer Cloud Sync bar
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 8f * scale);
        if (ImGui.Button(_loginShowCloudSync ? "▾ XSERVER CLOUD SYNC" : "▸ XSERVER CLOUD SYNC", new Vector2(innerW, 26f * scale)))
        {
            _loginShowCloudSync = !_loginShowCloudSync;
        }
        ImGui.PopStyleVar();

        if (_loginShowCloudSync)
        {
            ImGui.Spacing();
            ImGui.SetNextItemWidth(innerW - 92f * scale);
            ImGui.InputTextWithHint("##lsurl", "https://voidforge.local:8799", ref _syncUrlInput, 256);
            ImGui.SameLine(0f, 8f * scale);
            if (OrangeSmallButton("TEST SYNC##ltest"))
            {
                _engine.UpdateSyncSettings(_syncUrlInput, _syncProfileInput, _syncKeyInput, s.Settings.AutoSyncEnabled);
                _engine.TestSyncServer();
            }
            UiTextDisabled($"Status: {s.SyncStatusText}  •  Profile: {s.Settings.SyncProfileId}");
        }

        // Footer (flows naturally inside auto-sized card)
        ImGui.Dummy(new Vector2(0f, 10f * scale));
        UiTextDisabled($"Active Profile: {s.Settings.SyncProfileId}");
        ImGui.SameLine(cardW - 156f * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 8f * scale);
        if (ImGui.Button("EXIT TO DESKTOP##lexit", new Vector2(132f * scale, 28f * scale)))
        {
            _engine.SaveNow();
            ExitRequested?.Invoke();
        }
        ImGui.PopStyleVar();

        ImGui.End();
        ImGui.PopStyleColor(2);
        ImGui.PopStyleVar(3);
    }

    private void DrawLoginBonusModal(LoginBonusOffer offer, int width, int height, float scale)
    {
        if (!_frostbiteTexTried)
        {
            _frostbiteTexTried = true;
            _frostbiteTexId = TextureLoader.LoadPngTexture(Path.Combine("Assets", "Frostbite.png"), out _frostbiteTexW, out _frostbiteTexH);
        }

        bool showFrostbite = offer.GrantsFrostbiteGift || offer.DayStreak <= 1;
        ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(1.0f, 0.72f, 0.18f, 0.95f));
        ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0.075f, 0.082f, 0.115f, 0.97f));
        BeginCenteredModal(
            showFrostbite ? "★ EXCLUSIVE TESTER REWARD & LOGIN BONUS ★" : $"★ DAILY LOGIN REWARDS — DAY {offer.DayStreak} STREAK ★",
            width, height,
            showFrostbite ? 0.58f : 0.48f,
            showFrostbite ? 0.78f : 0.52f);

        var dl = ImGui.GetWindowDrawList();
        var availW = ImGui.GetContentRegionAvail().X;

        // Vibrant Gold/Orange Hero Banner
        var bMin = ImGui.GetCursorScreenPos();
        float bH = 48f * scale;
        dl.AddRectFilledMultiColor(bMin, new Vector2(bMin.X + availW, bMin.Y + bH), 0xEE2B1606, 0xEE18283B, 0xEE121E2E, 0xEE221105);
        dl.AddRect(bMin, new Vector2(bMin.X + availW, bMin.Y + bH), 0xFF22A8F5, 8f * scale, ImDrawFlags.None, 1.5f);
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + 6f * scale);
        ImGui.Indent(12f * scale);
        UiTextColored(new Vector4(1.0f, 0.84f, 0.25f, 1f),
            offer.DayStreak == 1
                ? "FIRST LOGIN BONUS: +5.00M CREDITS + FULLY INSURED STARTER SHIPS!"
                : $"DAY {offer.DayStreak} CONSECUTIVE LOGIN STREAK: +{GameEngine.FormatCr(offer.CreditsReward)}!");
        UiTextColored(new Vector4(0.45f, 0.90f, 1.0f, 1f),
            "Streak Schedule: Day 1 = 5M CR  |  Day 2 = +1M CR  |  Day 3 = +2M CR  |  +1M CR every consecutive day!");
        ImGui.Unindent(12f * scale);
        ImGui.SetCursorScreenPos(new Vector2(bMin.X, bMin.Y + bH + 8f * scale));

        if (showFrostbite)
        {
            UiTextColored(new Vector4(0.22f, 0.85f, 1.0f, 1f), "RARE EARLY-TESTER REWARD — NOT FREE FOREVER!");
            UiTextColoredWrapped(new Vector4(0.95f, 0.96f, 0.98f, 1f),
                "Thank you for logging in to play Voidforge during testing! The Frostbite Cryo-Barge (4.62M Cr value, FULLY INSURED) has been permanently added to your hangar.");
            ImGui.Spacing();

            if (_frostbiteTexId != 0 && _frostbiteTexW > 0 && _frostbiteTexH > 0)
            {
                float imgW = Math.Min(availW, 520f * scale);
                float imgH = imgW * (_frostbiteTexH / (float)_frostbiteTexW);
                float padX = Math.Max(0f, (availW - imgW) * 0.5f);
                if (padX > 0f) ImGui.SetCursorPosX(ImGui.GetCursorPosX() + padX);
                ImGui.Image((IntPtr)_frostbiteTexId, new Vector2(imgW, imgH));
                ImGui.Spacing();
            }
        }
        else
        {
            UiTextColoredWrapped(new Vector4(0.92f, 0.94f, 0.98f, 1f), offer.Summary);
        }

        ImGui.Separator();
        UiTextColored(new Vector4(1.0f, 0.82f, 0.24f, 1f), $"  ★ CREDITS REWARD: +{GameEngine.FormatCr(offer.CreditsReward)}");
        foreach (var kv in offer.MineralsReward)
            UiTextColored(new Vector4(0.32f, 0.84f, 1.0f, 1f), $"  ◆ {ResourceCatalog.Mineral(kv.Key).DisplayName}: +{kv.Value:N0} -> Station Hangar");
        foreach (var kv in offer.LootReward)
            UiTextColored(new Vector4(0.78f, 0.52f, 1.0f, 1f), $"  ✦ {ResourceCatalog.Loot(kv.Key).DisplayName}: +{kv.Value:N0} -> Station Hangar");
        if (offer.GrantsFreeInsurance)
            UiTextColored(new Vector4(0.20f, 0.92f, 0.50f, 1f), "  ★ DAY 7 BONUS: FREE HULL INSURANCE APPLIED TO ACTIVE SHIP!");
        ImGui.Spacing();
        if (OrangeButton(showFrostbite ? "CLAIM 5M LOGIN BONUS & FROSTBITE REWARD" : $"CLAIM DAY {offer.DayStreak} REWARDS (+{GameEngine.FormatCr(offer.CreditsReward)})"))
        {
            _engine.ClaimDailyLoginBonus();
        }
        ImGui.End();
        ImGui.PopStyleColor(2);
    }

    private void DrawVeteranRewardModal(ReturningPlayerRewardNotice notice, int width, int height, float scale)
    {
        ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(0.953f, 0.502f, 0.125f, 0.95f));
        ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0.075f, 0.082f, 0.115f, 0.97f));
        BeginCenteredModal("★ THANK YOU, RETURNING PILOT ★", width, height, 0.50f, 0.44f);

        string gamesList = string.Join(", ", notice.SourceGameNames);
        UiTextColored(new Vector4(1.0f, 0.84f, 0.25f, 1f), $"DETECTED SAVE ON DISK: {gamesList.ToUpperInvariant()}");
        UiTextColoredWrapped(new Vector4(0.92f, 0.94f, 0.98f, 1f),
            "Thank you for playing my other game(s)! Here is a small one-time thank-you gift for this Voidforge pilot profile.");
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        foreach (var modId in notice.ModuleIds)
        {
            string modName = GameCatalog.ModuleById.TryGetValue(modId, out var md) ? md.Name : modId;
            UiTextColored(new Vector4(0.32f, 0.84f, 1.0f, 1f), $"  ◆ {modName} -> Station Hangar (fits Frostbite Cryo-Barge)");
        }
        if (notice.TotalCreditsReward > 0L)
            UiTextColored(new Vector4(1.0f, 0.82f, 0.24f, 1f), $"  ★ CREDITS: +{GameEngine.FormatCr(notice.TotalCreditsReward)}");
        ImGui.Spacing();
        foreach (var note in notice.Notes)
            UiTextColoredWrapped(new Vector4(0.76f, 0.80f, 0.86f, 1f), note);

        ImGui.Spacing();
        if (OrangeButton("THANK YOU — CONTINUE"))
            _engine.DismissVeteranReward();

        ImGui.End();
        ImGui.PopStyleColor(2);
    }

    private void DrawAlienWarningModal(int width, int height, float scale)
    {
        ImGui.SetNextWindowPos(new Vector2(width * 0.5f, height * 0.5f), ImGuiCond.Always, new Vector2(0.5f, 0.5f));
        ImGui.SetNextWindowSize(new Vector2(width * 0.48f, height * 0.42f), ImGuiCond.Always);
        ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(0.94f, 0.24f, 0.24f, 1f));
        ImGui.Begin("WARNING — UNSTABLE XENORIFT (ALIEN SPACE)", ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove);
        UiTextColored(new Vector4(1f, 0.34f, 0.34f, 1f), "EXTREME LETHALITY WARNING — DO NOT GO AFK!");
        ImGui.Separator();
        UiTextWrapped("Inside Alien Space, rich Xenocrystals and XenoCores (540K+ Cr each) await — but escalating waves of Alien Leviathans will relentlessly hunt your ship and standard warp is LOCKED.");
        ImGui.Spacing();
        UiTextColoredWrapped(new Vector4(1f, 0.55f, 0.25f, 1f), "If you go AFK or fail to reach the Xenorift Extraction Conduit, YOUR SHIP WILL BE DESTROYED and all cargo lost (and uninsured ships lost forever!).");
        ImGui.Spacing();
        if (DangerSmallButton("BREACH XENORIFT NOW"))
        {
            _engine.ConfirmEnterAlienSpace();
        }
        ImGui.SameLine();
        if (ImGui.Button("CANCEL##xeno_cancel"))
        {
            _engine.CancelEnterAlienSpace();
        }
        ImGui.End();
        ImGui.PopStyleColor();
    }

    private void DrawFriendlyFireWarningModal(GameState s, int width, int height, float scale)
    {
        ImGui.SetNextWindowPos(new Vector2(width * 0.5f, height * 0.5f), ImGuiCond.Always, new Vector2(0.5f, 0.5f));
        ImGui.SetNextWindowSize(new Vector2(Math.Max(460f * scale, width * 0.44f), Math.Max(275f * scale, height * 0.38f)), ImGuiCond.Always);
        ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(0.94f, 0.24f, 0.24f, 1f));
        ImGui.Begin("WARNING — FRIENDLY FIRE ENGAGEMENT", ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove);
        string targetName = string.IsNullOrWhiteSpace(s.PendingFriendlyFireTargetName) ? "this friendly vessel" : s.PendingFriendlyFireTargetName;
        UiTextColored(new Vector4(1f, 0.34f, 0.34f, 1f), $"ARE YOU SURE YOU WANT TO FIRE ON {targetName.ToUpperInvariant()}?");
        ImGui.Separator();
        UiTextWrapped("Engaging friendly NPCs is a criminal act with severe consequences:");
        ImGui.Spacing();
        UiTextColoredWrapped(new Vector4(1f, 0.68f, 0.25f, 1f), "• Regional Standing drops (-1 on attack, -2 on kill) in the current region.");
        UiTextColoredWrapped(new Vector4(1f, 0.34f, 0.34f, 1f), "• AEGIS Police (Interceptors, Battlecruisers, and Dreadnoughts) will warp in and engage you in High-Sec and Low-Sec (Security >= 0.1).");
        UiTextColoredWrapped(new Vector4(0.85f, 0.85f, 0.90f, 1f), "• Nearby friendly vessels and defense allies may retaliate or flee.");
        ImGui.Spacing();
        UiTextDisabled("This is a one-time warning. Once confirmed, you can freely engage targeted friendlies.");
        ImGui.Spacing();
        if (DangerSmallButton("YES, FIRE ON FRIENDLY"))
        {
            _engine.ConfirmFriendlyFireWarning();
        }
        ImGui.SameLine();
        if (ImGui.Button("CANCEL##ff_cancel"))
        {
            _engine.CancelFriendlyFireWarning();
        }
        ImGui.End();
        ImGui.PopStyleColor();
    }

    private void DrawModuleInfoWindow(GameState s, int width, int height, float scale)
    {
        if (_inspectedModuleId == null || !GameCatalog.ModuleById.TryGetValue(_inspectedModuleId, out var def))
            return;

        float winX = Math.Clamp(_inspectedModulePos.X - 160f * scale, 16f, Math.Max(16f, width - 380f * scale));
        float winY = Math.Clamp(_inspectedModulePos.Y - 190f * scale, 16f, Math.Max(16f, height - 260f * scale));
        ImGui.SetNextWindowPos(new Vector2(winX, winY), ImGuiCond.Appearing);
        ImGui.SetNextWindowSize(new Vector2(350f * scale, 0f), ImGuiCond.Appearing);

        bool open = true;
        if (ImGui.Begin("MODULE INFO##ModuleInfoWin", ref open, ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings))
        {
            long sellValue = Math.Max(1_000L, (long)Math.Round(def.Price * 0.70));
            UiTextColored(new Vector4(0.169f, 0.584f, 0.910f, 1f), $"{def.Name} ({def.ShortName})");
            UiTextDisabled($"Slot: {def.Slot}  |  Category: {def.Category}");
            UiTextDisabled($"Market Price: {GameEngine.FormatCr(def.Price)}  |  Vault Sell: {GameEngine.FormatCr(sellValue)}");
            ImGui.Separator();

            ImGui.PushTextWrapPos(320f * scale);
            ImGui.TextUnformatted(def.Description ?? "");
            ImGui.PopTextWrapPos();
            ImGui.Spacing();

            if (def.CycleSeconds > 0f)
                UiText($"Cycle: {def.CycleSeconds:0.1}s  |  Cap Cost: {def.CapCost:0}  |  Range: {def.RangeKm:0} km  |  Power: {def.PowerValue:0.##}");
            else
                UiText($"Passive Bonus Value: {def.PowerValue:0.##}");

            if (def.RequiresDreadnought)
                UiTextColored(new Vector4(0.98f, 0.56f, 0.14f, 1f), "Requires: Capital Dreadnought");
            if (def.RequiresBarge)
                UiTextColored(new Vector4(0.98f, 0.56f, 0.14f, 1f), "Requires: Mining Barge or Exhumer");

            ImGui.Separator();
            if (_inspectedModuleSlotIndex >= 0 && s.FlightMode != FlightMode.Docked)
            {
                var fitted = s.Modules.FirstOrDefault(m => m.SlotIndex == _inspectedModuleSlotIndex && m.ModuleId == def.Id);
                if (fitted != null)
                {
                    if (def.Category == ModuleCategory.RiftDrive && !s.InAlienSpace)
                    {
                        if (OrangeSmallButton("ENTER ALIEN XENORIFT##mi_rift"))
                        {
                            _engine.RequestEnterAlienSpace();
                            open = false;
                        }
                        ImGui.SameLine();
                    }
                    else if (def.CycleSeconds > 0f)
                    {
                        if (OrangeSmallButton(fitted.Active ? "DEACTIVATE##mi_tog" : "ACTIVATE##mi_tog"))
                        {
                            _engine.ToggleModule(fitted.SlotIndex);
                        }
                        ImGui.SameLine();
                    }
                }
            }

            if (ImGui.SmallButton("CLOSE##mi_close") || ImGui.IsKeyPressed(ImGuiKey.Escape))
                open = false;
        }
        ImGui.End();

        if (!open)
        {
            _inspectedModuleId = null;
            _inspectedModuleSlotIndex = -1;
        }
    }

    // ===================== CRASH-SAFE IMGUI TEXT HELPERS =====================
    // Never pass unescaped strings to cimgui's printf-vararg functions (igText, igTextColored, etc.)
    // because any "%s", "%S", "%p", "%e" in descriptions causes an immediate native access violation.

    private static void UiText(string? text)
    {
        ImGui.TextUnformatted(text ?? "");
    }

    private static void UiTextColored(Vector4 col, string? text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, col);
        ImGui.TextUnformatted(text ?? "");
        ImGui.PopStyleColor();
    }

    private static void UiTextDisabled(string? text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled]);
        ImGui.TextUnformatted(text ?? "");
        ImGui.PopStyleColor();
    }

    private static void UiTextWrapped(string? text)
    {
        ImGui.PushTextWrapPos(0f);
        ImGui.TextUnformatted(text ?? "");
        ImGui.PopTextWrapPos();
    }

    private static void UiTextColoredWrapped(Vector4 col, string? text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, col);
        ImGui.PushTextWrapPos(0f);
        ImGui.TextUnformatted(text ?? "");
        ImGui.PopTextWrapPos();
        ImGui.PopStyleColor();
    }

    private static void UiBulletText(string? text)
    {
        ImGui.Bullet();
        ImGui.SameLine();
        ImGui.TextUnformatted(text ?? "");
    }

    private static void UiTooltip(string? text)
    {
        ImGui.BeginTooltip();
        ImGui.PushTextWrapPos(360f);
        ImGui.TextUnformatted(text ?? "");
        ImGui.PopTextWrapPos();
        ImGui.EndTooltip();
    }

    private static void BeginCenteredModal(string title, int width, int height, float wPct, float hPct)
    {
        ImGui.SetNextWindowPos(new Vector2(width * 0.5f, height * 0.5f), ImGuiCond.Always, new Vector2(0.5f, 0.5f));
        ImGui.SetNextWindowSize(new Vector2(width * wPct, height * hPct), ImGuiCond.Always);
        ImGui.SetNextWindowBgAlpha(0.94f);
        ImGui.Begin(title, ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove);
    }

    private static bool OrangeButton(string label)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.000f, 0.471f, 0.831f, 1f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.169f, 0.584f, 0.910f, 1f));
        ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.98f, 0.98f, 0.99f, 1f));
        bool clicked = ImGui.Button(label);
        ImGui.PopStyleColor(3);
        return clicked;
    }

    private static bool GreenButton(string label)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.133f, 0.773f, 0.369f, 1f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.200f, 0.880f, 0.480f, 1f));
        ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.07f, 0.07f, 0.08f, 1f));
        bool clicked = ImGui.Button(label);
        ImGui.PopStyleColor(3);
        return clicked;
    }

    private static bool GreenSmallButton(string label)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(8f, 3f));
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.133f, 0.773f, 0.369f, 1f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.200f, 0.880f, 0.480f, 1f));
        ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.07f, 0.07f, 0.08f, 1f));
        bool clicked = ImGui.Button(label);
        ImGui.PopStyleColor(3);
        ImGui.PopStyleVar();
        return clicked;
    }

    private static bool OrangeSmallButton(string label)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(8f, 3f));
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.000f, 0.471f, 0.831f, 1f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.169f, 0.584f, 0.910f, 1f));
        ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.98f, 0.98f, 0.99f, 1f));
        bool clicked = ImGui.Button(label);
        ImGui.PopStyleColor(3);
        ImGui.PopStyleVar();
        return clicked;
    }

    private static bool DangerSmallButton(string label)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(8f, 3f));
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.200f, 0.078f, 0.090f, 1f));        // #331417
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.937f, 0.267f, 0.267f, 1f)); // #EF4444
        ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(0.957f, 0.957f, 0.961f, 1f));          // #F4F4F5
        bool clicked = ImGui.Button(label);
        ImGui.PopStyleColor(3);
        ImGui.PopStyleVar();
        return clicked;
    }

    private static Vector4 HexToVec4(uint argb) => new(
        ((argb >> 16) & 0xFF) / 255f,
        ((argb >> 8) & 0xFF) / 255f,
        (argb & 0xFF) / 255f,
        ((argb >> 24) & 0xFF) / 255f);

    private static Vector4 GetEntityColor(SpaceEntity e) => e.Type switch
    {
        EntityType.PirateRat    => e.IsDreadnought ? new Vector4(0.98f, 0.52f, 0.14f, 1f) : e.IsAlien ? new Vector4(0.20f, 0.96f, 0.58f, 1f) : new Vector4(0.96f, 0.30f, 0.30f, 1f),
        EntityType.Station      => new Vector4(0.20f, 0.85f, 0.45f, 1f),
        EntityType.Stargate     => new Vector4(0.25f, 0.78f, 1.0f, 1f),
        EntityType.RiftExit     => new Vector4(0.20f, 0.96f, 0.62f, 1f),
        EntityType.Stash        => new Vector4(0.76f, 0.52f, 1.0f, 1f),
        EntityType.SovBeacon    => new Vector4(0.169f, 0.584f, 0.910f, 1f),
        EntityType.Wreck        => new Vector4(0.86f, 0.58f, 0.28f, 1f),
        EntityType.MoonNode     => new Vector4(0.72f, 0.82f, 0.96f, 1f),
        EntityType.SentryTurret => new Vector4(0.32f, 0.90f, 0.56f, 1f),
        EntityType.NpcMiner     => new Vector4(0.96f, 0.80f, 0.34f, 1f),
        EntityType.NpcAlly      => new Vector4(0.22f, 0.96f, 0.64f, 1f),
        EntityType.WarpBubble   => new Vector4(0.96f, 0.28f, 0.42f, 1f),
        EntityType.Asteroid     => e.OreType.HasValue
            ? new Vector4(
                Math.Clamp(ResourceCatalog.Ore(e.OreType.Value).R * 0.65f + 0.35f, 0.45f, 1f),
                Math.Clamp(ResourceCatalog.Ore(e.OreType.Value).G * 0.65f + 0.35f, 0.45f, 1f),
                Math.Clamp(ResourceCatalog.Ore(e.OreType.Value).B * 0.65f + 0.35f, 0.45f, 1f), 1f)
            : new Vector4(0.86f, 0.88f, 0.92f, 1f),
        _ => new Vector4(0.92f, 0.92f, 0.94f, 1f)
    };

    private static Vector4 GetWarpSiteColor(WarpSiteType type) => type switch
    {
        WarpSiteType.Station       => new Vector4(0.20f, 0.85f, 0.45f, 1f),
        WarpSiteType.Stargate      => new Vector4(0.25f, 0.78f, 1.0f, 1f),
        WarpSiteType.AsteroidBelt  => new Vector4(0.95f, 0.66f, 0.28f, 1f),
        WarpSiteType.CombatAnomaly => new Vector4(0.96f, 0.30f, 0.30f, 1f),
        WarpSiteType.Moon          => new Vector4(0.72f, 0.82f, 0.96f, 1f),
        WarpSiteType.StashSite     => new Vector4(0.76f, 0.52f, 1.0f, 1f),
        WarpSiteType.SovConquest   => new Vector4(0.169f, 0.584f, 0.910f, 1f),
        _                          => new Vector4(0.92f, 0.92f, 0.94f, 1f)
    };

    private static void DrawWarpSiteIcon(ImDrawListPtr dl, Vector2 c, float r, WarpSiteType type, Vector4 col)
    {
        var mapped = type switch
        {
            WarpSiteType.Station       => EntityType.Station,
            WarpSiteType.Stargate      => EntityType.Stargate,
            WarpSiteType.AsteroidBelt  => EntityType.Asteroid,
            WarpSiteType.CombatAnomaly => EntityType.PirateRat,
            WarpSiteType.Moon          => EntityType.MoonNode,
            WarpSiteType.StashSite     => EntityType.Stash,
            WarpSiteType.SovConquest   => EntityType.SovBeacon,
            _                          => EntityType.Asteroid
        };
        DrawEntityIcon(dl, c, r, mapped, col, locked: false);
    }

    private static void DrawEntityIcon(ImDrawListPtr dl, Vector2 c, float r, EntityType type, Vector4 color, bool locked)
    {
        uint col = ImGui.ColorConvertFloat4ToU32(color);
        float t = MathF.Max(1.3f, r * 0.26f);

        switch (type)
        {
            case EntityType.PirateRat:
                // Hostile filled crimson diamond with cross-ticks
                dl.AddQuadFilled(
                    new Vector2(c.X, c.Y - r), new Vector2(c.X + r, c.Y),
                    new Vector2(c.X, c.Y + r), new Vector2(c.X - r, c.Y), col);
                break;

            case EntityType.Asteroid:
                // Faceted hexagonal ore rock
                dl.AddNgonFilled(c, r * 0.92f, col, 6);
                break;

            case EntityType.Station:
                // Starport square frame + solid core diamond
                dl.AddRect(new Vector2(c.X - r, c.Y - r), new Vector2(c.X + r, c.Y + r), col, 1.5f, ImDrawFlags.None, t);
                dl.AddQuadFilled(
                    new Vector2(c.X, c.Y - r * 0.55f), new Vector2(c.X + r * 0.55f, c.Y),
                    new Vector2(c.X, c.Y + r * 0.55f), new Vector2(c.X - r * 0.55f, c.Y), col);
                break;

            case EntityType.WarpBubble:
                // Magenta interdiction core + dashed hex field
                dl.AddNgon(c, r * 1.05f, col, 6, t);
                dl.AddCircleFilled(c, r * 0.42f, col, 10);
                break;

            case EntityType.Stargate:
                // Cyan double-ring jump portal
                dl.AddCircle(c, r, col, 16, t);
                dl.AddCircleFilled(c, r * 0.42f, col, 12);
                break;

            case EntityType.RiftExit:
                // Emerald Xenorift extraction portal
                dl.AddCircle(c, r * 1.08f, col, 18, t * 1.2f);
                dl.AddCircle(c, r * 0.65f, col, 14, t);
                dl.AddCircleFilled(c, r * 0.30f, col, 10);
                break;

            case EntityType.Wreck:
                // Salvageable hollow triangle
                dl.AddTriangle(
                    new Vector2(c.X, c.Y - r),
                    new Vector2(c.X + r, c.Y + r * 0.85f),
                    new Vector2(c.X - r, c.Y + r * 0.85f), col, t);
                break;

            case EntityType.Stash:
                // Relic vault hollow diamond + glowing core dot
                dl.AddQuad(
                    new Vector2(c.X, c.Y - r), new Vector2(c.X + r, c.Y),
                    new Vector2(c.X, c.Y + r), new Vector2(c.X - r, c.Y), col, t);
                dl.AddCircleFilled(c, r * 0.34f, col, 10);
                break;

            case EntityType.SovBeacon:
                // Gold 4-point sovereignty star/cross + ring
                dl.AddCircle(c, r * 0.72f, col, 12, t);
                dl.AddLine(new Vector2(c.X - r * 1.15f, c.Y), new Vector2(c.X + r * 1.15f, c.Y), col, t);
                dl.AddLine(new Vector2(c.X, c.Y - r * 1.15f), new Vector2(c.X, c.Y + r * 1.15f), col, t);
                break;

            case EntityType.MoonNode:
                // Moon sphere with tilted orbit ring
                dl.AddCircleFilled(c, r * 0.65f, col, 14);
                dl.AddEllipse(c, new Vector2(r * 1.2f, r * 0.45f), col, -0.4f, 16, t * 0.85f);
                break;

            case EntityType.SentryTurret:
                // Upward defense turret chevron
                dl.AddTriangleFilled(
                    new Vector2(c.X, c.Y - r),
                    new Vector2(c.X + r * 0.85f, c.Y + r * 0.75f),
                    new Vector2(c.X - r * 0.85f, c.Y + r * 0.75f), col);
                break;

            default:
                dl.AddCircle(c, r * 0.9f, col, 14, t);
                break;
        }

        if (locked)
        {
            // Orange target-lock reticle ring around icon
            dl.AddCircle(c, r * 1.38f, 0xFFD47800, 16, MathF.Max(1.4f, t));
        }
    }

    private void DrawVictoryOverlay(GameState s, float width, float height, float scale)
    {
        ImGui.SetNextWindowPos(new Vector2(width * 0.15f, height * 0.12f), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(width * 0.70f, height * 0.76f), ImGuiCond.Always);

        ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0.04f, 0.06f, 0.09f, 0.95f));
        ImGui.PushStyleColor(ImGuiCol.TitleBgActive, new Vector4(0.95f, 0.75f, 0.10f, 0.85f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 12f * scale);

        if (ImGui.Begin("★ SOVEREIGN LEGACY — THANKS FOR PLAYING VOIDFORGE!##victory_modal", ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoResize))
        {
            ImGui.Spacing();
            ImGui.TextColored(new Vector4(0.98f, 0.84f, 0.12f, 1f), "★ BADGE UNLOCKED: SOVEREIGN CONQUEROR OF VOIDFORGE ★");
            ImGui.TextColored(new Vector4(0.20f, 0.90f, 0.65f, 1f), "THANK YOU FOR PLAYING VOIDFORGE!");
            ImGui.Separator();
            ImGui.Spacing();

            ImGui.TextWrapped("Commander, thank you for journeying from Helios Prime all the way to conquering Apex Throne! You defeated the Voidforge Sovereign Dreadnought and claimed complete control of the galaxy. Your Sovereign Conqueror Badge is now permanently displayed in your command bar.");
            ImGui.Spacing();

            ImGui.TextColored(new Vector4(0.20f, 0.85f, 0.95f, 1f), "SOVEREIGN VICTORY REWARDS:");
            ImGui.TextColored(new Vector4(0.98f, 0.84f, 0.12f, 1f), "  * +500,000,000 CR Sovereign Victory Bonus");
            ImGui.TextColored(new Vector4(0.20f, 0.85f, 0.95f, 1f), "  * Quantum Sovereignty Crown & Sovereign Conqueror Badge");
            ImGui.TextColored(new Vector4(0.000f, 0.471f, 0.831f, 1f), $"  * Systems Conquered: {s.ConqueredSystems.Count} / {GalaxyMap.Systems.Count}");
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            int maxedSkills = s.SkillLevels.Values.Count(v => v >= 5);
            ImGui.TextColored(new Vector4(0.98f, 0.84f, 0.12f, 1f), "COMMANDER'S HALL OF FAME STATS:");
            ImGui.BulletText($"Liquid Credits: {GameEngine.FormatCr(s.Credits)}");
            ImGui.BulletText($"Lifetime Combat Bounties: {GameEngine.FormatCr(s.Wealth.LifetimeRattingCr)} ({s.Wealth.TotalRatsDestroyed:N0} hostiles destroyed)");
            ImGui.BulletText($"Lifetime Mining Revenue: {GameEngine.FormatCr(s.Wealth.LifetimeMiningCr)} ({s.Wealth.TotalOreMinedM3:N0} m3 mined)");
            ImGui.BulletText($"Hidden Stashes Cracked: {s.Wealth.TotalStashesCracked:N0}");
            ImGui.BulletText($"Fleet Size: {s.OwnedShipIds.Count} ships  |  Active Moon Extractors: {s.MoonExtractors.Count}  |  Maxed Skills (Lv.5): {maxedSkills}");
            ImGui.Spacing();

            ImGui.TextColored(new Vector4(0.20f, 0.85f, 0.95f, 1f), "ENDLESS ENDGAME GOALS:");
            ImGui.BulletText("Push deeper into Alien Xenorift waves for massive XenoCore & Xenocrystal hauls");
            ImGui.BulletText("Deploy unlimited Moon Extractors across every Border-Sec & Void-Sec moon (Moon Harvesting Lv.5)");
            ImGui.BulletText("Hunt Sovereign & Dreadnought bosses for capital salvage jackpots");
            ImGui.BulletText("Max out every skill, ship hull, and conquered system upgrade");
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            if (OrangeButton("CONTINUE OWNING (KEEP EMPIRE)"))
            {
                _engine.SetOverlay(ActiveOverlay.None);
            }

            ImGui.SameLine();

            if (ImGui.Button("START NEW GAME"))
            {
                ImGui.OpenPopup("ConfirmNewGamePopup");
            }

            if (ImGui.BeginPopupModal("ConfirmNewGamePopup", ImGuiWindowFlags.AlwaysAutoResize))
            {
                ImGui.Text("Are you sure you want to reset your save and start a new game from Helios Prime?");
                ImGui.Spacing();
                if (ImGui.Button("YES, START NEW GAME"))
                {
                    ImGui.CloseCurrentPopup();
                    _engine.StartNewGame();
                }
                ImGui.SameLine();
                if (ImGui.Button("CANCEL"))
                {
                    ImGui.CloseCurrentPopup();
                }
                ImGui.EndPopup();
            }

            ImGui.End();
        }

        ImGui.PopStyleVar();
        ImGui.PopStyleColor(2);
    }

    private static Vector4 TrophyTierColor(TrophyDifficulty d) => d switch
    {
        TrophyDifficulty.Bronze => new Vector4(0.80f, 0.50f, 0.25f, 1f),
        TrophyDifficulty.Silver => new Vector4(0.76f, 0.80f, 0.86f, 1f),
        TrophyDifficulty.Gold => new Vector4(0.98f, 0.78f, 0.20f, 1f),
        TrophyDifficulty.Platinum => new Vector4(0.35f, 0.86f, 1.0f, 1f),
        _ => new Vector4(0.85f, 0.85f, 0.88f, 1f)
    };

    private void DrawTrophyToast(string title, TrophyDifficulty diff, int width, int height, float scale)
    {
        float toastW = MathF.Min(width - 32f, 360f * scale);
        float toastH = 66f * scale;
        float x = (width - toastW) * 0.5f;
        float y = 62f * scale;

        var tierCol = TrophyTierColor(diff);
        ImGui.SetNextWindowPos(new Vector2(x, y), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(toastW, toastH), ImGuiCond.Always);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0.08f, 0.08f, 0.10f, 0.96f));
        ImGui.PushStyleColor(ImGuiCol.Border, tierCol);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 10f * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1.6f);

        if (ImGui.Begin("##TrophyToast",
                ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove |
                ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoSavedSettings))
        {
            UiTextColored(tierCol, $"TROPHY UNLOCKED  [{diff.ToString().ToUpperInvariant()}]");
            UiTextColored(new Vector4(0.96f, 0.96f, 0.97f, 1f), title);
        }
        ImGui.End();
        ImGui.PopStyleVar(2);
        ImGui.PopStyleColor(2);
    }

    private int _trophyOverlayTab; // 0 = Trophies, 1 = Scoreboards

    private void DrawTrophiesOverlay(GameState s, int width, int height, float scale)
    {
        float modalW = MathF.Min(width - 80f * scale, 980f * scale);
        float modalH = MathF.Min(height - 90f * scale, 720f * scale);
        ImGui.SetNextWindowPos(new Vector2((width - modalW) * 0.5f, (height - modalH) * 0.5f), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(modalW, modalH), ImGuiCond.Always);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0.071f, 0.071f, 0.082f, 0.98f));
        ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(0.953f, 0.502f, 0.125f, 0.75f));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 12f * scale);

        if (ImGui.Begin("TROPHIES & SCOREBOARDS##TrophiesOverlay",
            ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoMove |
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            int unlockedCount = s.UnlockedTrophyIds.Count;
            int totalCount = TrophyCatalog.All.Count;
            float frac = totalCount > 0 ? (float)unlockedCount / totalCount : 0f;

            UiTextColored(new Vector4(0.953f, 0.502f, 0.125f, 1f), $"VOIDFORGE  —  {unlockedCount} / {totalCount} TROPHIES");
            ImGui.SameLine();
            UiTextColored(s.GameJoltConnected ? new Vector4(0.133f, 0.773f, 0.369f, 1f) : new Vector4(0.631f, 0.631f, 0.667f, 1f),
                $"   |   Game Jolt (#{TrophyCatalog.GameJoltGameId}): {s.GameJoltStatusText}");

            // Tab selector + action buttons
            ImGui.PushStyleColor(ImGuiCol.Button, _trophyOverlayTab == 0 ? new Vector4(0.953f, 0.502f, 0.125f, 1f) : new Vector4(0.15f, 0.15f, 0.18f, 1f));
            ImGui.PushStyleColor(ImGuiCol.Text, _trophyOverlayTab == 0 ? new Vector4(0.07f, 0.07f, 0.08f, 1f) : new Vector4(0.90f, 0.90f, 0.92f, 1f));
            if (ImGui.SmallButton($"TROPHIES ({unlockedCount}/{totalCount})"))
                _trophyOverlayTab = 0;
            ImGui.PopStyleColor(2);

            ImGui.SameLine();
            ImGui.PushStyleColor(ImGuiCol.Button, _trophyOverlayTab == 1 ? new Vector4(0.953f, 0.502f, 0.125f, 1f) : new Vector4(0.15f, 0.15f, 0.18f, 1f));
            ImGui.PushStyleColor(ImGuiCol.Text, _trophyOverlayTab == 1 ? new Vector4(0.07f, 0.07f, 0.08f, 1f) : new Vector4(0.90f, 0.90f, 0.92f, 1f));
            if (ImGui.SmallButton("SCOREBOARDS"))
            {
                _trophyOverlayTab = 1;
                if (!s.GameJoltScoresLoading && s.GameJoltScores.Count == 0)
                    _engine.FetchGameJoltScores(s.GameJoltSelectedBoardId);
            }
            ImGui.PopStyleColor(2);

            ImGui.SameLine();
            if (ImGui.SmallButton("GJ SETTINGS"))
                _engine.SetOverlay(ActiveOverlay.Settings);
            ImGui.SameLine();
            if (ImGui.SmallButton("CLOSE"))
                _engine.SetOverlay(ActiveOverlay.None);

            ImGui.Separator();
            ImGui.Spacing();

            if (_trophyOverlayTab == 0)
            {
                ImGui.ProgressBar(frac, new Vector2(-1f, 16f * scale), $"{(int)(frac * 100)}%");
                ImGui.Spacing();

                if (ImGui.BeginChild("##TrophyList", new Vector2(0, 0), ImGuiChildFlags.None))
                {
                    foreach (var def in TrophyCatalog.All)
                    {
                        bool unlocked = s.UnlockedTrophyIds.Contains(def.Id);
                        var tierCol = TrophyTierColor(def.Difficulty);

                        ImGui.PushStyleColor(ImGuiCol.ChildBg, unlocked
                            ? new Vector4(0.11f, 0.12f, 0.14f, 0.98f)
                            : new Vector4(0.085f, 0.085f, 0.098f, 0.90f));
                        ImGui.PushStyleColor(ImGuiCol.Border, unlocked
                            ? new Vector4(tierCol.X, tierCol.Y, tierCol.Z, 0.65f)
                            : new Vector4(0.17f, 0.17f, 0.20f, 0.7f));
                        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 8f * scale);

                        if (ImGui.BeginChild($"##tr_{def.Id}", new Vector2(0, 0),
                            ImGuiChildFlags.Borders | ImGuiChildFlags.AutoResizeY,
                            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
                        {
                            UiTextColored(unlocked ? tierCol : new Vector4(0.45f, 0.45f, 0.50f, 1f),
                                $"[{def.Difficulty.ToString().ToUpperInvariant()}]");
                            ImGui.SameLine();
                            UiTextColored(unlocked ? new Vector4(0.96f, 0.96f, 0.97f, 1f) : new Vector4(0.62f, 0.62f, 0.67f, 1f),
                                def.Title);
                            ImGui.SameLine();
                            UiTextDisabled($"({def.Category})");
                            ImGui.SameLine();
                            UiTextColored(unlocked ? new Vector4(0.133f, 0.773f, 0.369f, 1f) : new Vector4(0.45f, 0.45f, 0.50f, 1f),
                                unlocked ? "  [UNLOCKED]" : "  [LOCKED]");

                            ImGui.PushTextWrapPos(0f);
                            UiTextDisabled(def.Description);
                            ImGui.PopTextWrapPos();
                        }
                        ImGui.EndChild();
                        ImGui.PopStyleVar();
                        ImGui.PopStyleColor(2);
                        ImGui.Spacing();
                    }
                }
                ImGui.EndChild();
            }
            else
            {
                // Scoreboard selector row
                for (int i = 0; i < ScoreboardCatalog.All.Count; i++)
                {
                    var b = ScoreboardCatalog.All[i];
                    if (i > 0) ImGui.SameLine();
                    bool sel = string.Equals(s.GameJoltSelectedBoardId, b.Id, StringComparison.OrdinalIgnoreCase);
                    ImGui.PushStyleColor(ImGuiCol.Button, sel ? new Vector4(0.953f, 0.502f, 0.125f, 1f) : new Vector4(0.15f, 0.15f, 0.18f, 1f));
                    ImGui.PushStyleColor(ImGuiCol.Text, sel ? new Vector4(0.07f, 0.07f, 0.08f, 1f) : new Vector4(0.88f, 0.88f, 0.92f, 1f));
                    if (ImGui.SmallButton(b.Name))
                        _engine.FetchGameJoltScores(b.Id);
                    ImGui.PopStyleColor(2);
                }

                var activeBoard = ScoreboardCatalog.ById.TryGetValue(s.GameJoltSelectedBoardId, out var found)
                    ? found : ScoreboardCatalog.All[0];
                var (_, myDisplay) = ScoreboardCatalog.Evaluate(activeBoard.Id, s);

                ImGui.Spacing();
                UiTextColored(new Vector4(0.953f, 0.502f, 0.125f, 1f), $"YOUR SCORE: {myDisplay}");
                ImGui.SameLine();
                UiTextDisabled($"  —  {activeBoard.Description}");

                if (s.GameJoltConnected)
                {
                    if (ImGui.SmallButton("SYNC MY SCORES"))
                        _engine.SyncGameJoltScores(force: true);
                    ImGui.SameLine();
                }
                if (ImGui.SmallButton("REFRESH"))
                    _engine.FetchGameJoltScores(activeBoard.Id);
                ImGui.SameLine();
                UiTextDisabled(s.GameJoltScoresLoading ? "Loading..." : s.GameJoltScoresStatus);

                ImGui.Spacing();
                if (ImGui.BeginChild("##ScoreboardList", new Vector2(0, 0), ImGuiChildFlags.Borders))
                {
                    if (s.GameJoltScores.Count == 0)
                    {
                        UiTextDisabled(s.GameJoltScoresLoading
                            ? "Fetching Game Jolt scoreboard..."
                            : "No scores yet. Sign in to Game Jolt and click SYNC MY SCORES!");
                    }
                    else if (ImGui.BeginTable("##GjScoresTable", 4,
                        ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp))
                    {
                        ImGui.TableSetupColumn("RANK", ImGuiTableColumnFlags.WidthFixed, 56f * scale);
                        ImGui.TableSetupColumn("PILOT", ImGuiTableColumnFlags.WidthStretch, 1.5f);
                        ImGui.TableSetupColumn("SCORE", ImGuiTableColumnFlags.WidthStretch, 1.2f);
                        ImGui.TableSetupColumn("RECORDED", ImGuiTableColumnFlags.WidthStretch, 1.0f);
                        ImGui.TableHeadersRow();

                        string myUser = s.Settings.GameJoltUsername ?? "";
                        foreach (var entry in s.GameJoltScores)
                        {
                            bool isMe = !string.IsNullOrWhiteSpace(myUser) &&
                                        string.Equals(entry.PlayerName, myUser, StringComparison.OrdinalIgnoreCase);
                            var rowCol = isMe
                                ? new Vector4(0.953f, 0.502f, 0.125f, 1f)
                                : (entry.Rank <= 3 ? new Vector4(0.98f, 0.78f, 0.20f, 1f) : new Vector4(0.92f, 0.92f, 0.95f, 1f));

                            ImGui.TableNextRow();
                            ImGui.TableNextColumn();
                            UiTextColored(rowCol, $"#{entry.Rank}");
                            ImGui.TableNextColumn();
                            UiTextColored(rowCol, entry.PlayerName);
                            ImGui.TableNextColumn();
                            UiTextColored(rowCol, entry.ScoreText);
                            ImGui.TableNextColumn();
                            UiTextDisabled(entry.StoredAt);
                        }
                        ImGui.EndTable();
                    }
                }
                ImGui.EndChild();
            }
        }
        ImGui.End();
        ImGui.PopStyleVar();
        ImGui.PopStyleColor(2);
    }
}
