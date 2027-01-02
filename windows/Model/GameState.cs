using System;
using System.Collections.Generic;
using System.Linq;

namespace Voidforge.Model;

public enum EntityType
{
    Asteroid,
    PirateRat,
    Wreck,
    Stash,
    MoonNode,
    SovBeacon,
    Station,
    Stargate,
    SentryTurret,
    WarpBubble,
    RiftExit,
    Landmark,
    NpcMiner,
    NpcAlly,
    NpcTraffic
}

public enum EnemyRole
{
    Interceptor,
    Skirmisher,
    Sniper,
    Brawler,
    Ewar,
    Logistics,
    Commander,
    Dreadnought
}

public enum GameplayMode
{
    Easy,      // AFK-Friendly: 1.5x income, 0.5x costs, zero ship loss, emergency citadel retreat
    Normal,    // Standard Risk: 1.0x income, 1.0x costs, standard world hazards & ship loss
    Hard,      // Constrained Economy: 0.6x income, 1.5x costs, demanding recovery
    Survivor   // Severe Economic Simulation: 0.35x income, 2.0x costs, long-term asset strategy
}

public enum FlightMode
{
    Docked,
    Idle,
    Approach,
    Orbit,
    KeepAtRange,
    Aligning,
    Warping,
    Jumping,
    ManualForward,
    MoveToPoint
}

public enum WarpSiteType
{
    Station,
    AsteroidBelt,
    IceField,
    CombatAnomaly,
    Moon,
    StashSite,
    SovConquest,
    Stargate
}

public enum ActiveOverlay
{
    None,
    Station,
    StarMap,
    Skills,
    Moons,
    Conquest,
    Wealth,
    Cargo,
    MiningGuide,
    Contracts,
    Trophies,
    Settings,
    Victory
}

public enum ContractType
{
    BountyHunt,
    MiningQuota,
    RelicRecovery,
    RefiningOrder,
    MarketDelivery,
    SystemSurvey
}

public sealed class AgentContract
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public ContractType Type { get; set; }
    public int Tier { get; set; } = 1; // 1 = Standard, 2 = Priority, 3 = Elite
    public int TargetAmount { get; set; } = 1;
    public int CurrentAmount { get; set; }
    public long RewardCr { get; set; }
    public MineralType? BonusMineral { get; set; }
    public int BonusMineralQty { get; set; }
    public int SkillBoostSeconds { get; set; }
    public float StandingGain { get; set; } = 0.25f;
    public bool Accepted { get; set; }
    public bool Completed => CurrentAmount >= TargetAmount;
}

public sealed class WarpSite
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public WarpSiteType Type { get; set; }
    public string Subtitle { get; set; } = "";
    public float DistanceAu { get; set; }
    public float SystemX { get; set; }
    public float SystemZ { get; set; }
    public string? TargetSystemId { get; set; }
    public string? MoonId { get; set; }
    public int DifficultyTier { get; set; } = 1;
    public bool Discovered { get; set; } = true;
}

public sealed class SpaceEntity
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public EntityType Type { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public float Radius { get; set; }
    public OreType? OreType { get; set; }
    public int RemainingUnits { get; set; }
    public int MaxUnits { get; set; }
    public float Shield { get; set; }
    public float MaxShield { get; set; }
    public float Armor { get; set; }
    public float MaxArmor { get; set; }
    public float Hull { get; set; }
    public float MaxHull { get; set; }
    public float Dps { get; set; }
    public float AttackRangeKm { get; set; } = 16f;
    public long BountyCr { get; set; }
    public float SpeedMs { get; set; }
    public Dictionary<LootItemType, int> LootItems { get; set; } = new();
    public Dictionary<OreType, int> LootOres { get; set; } = new();
    public long LootCredits { get; set; }
    public float CrackProgress { get; set; }
    public string? MoonId { get; set; }
    public string? TargetSystemId { get; set; }
    public int ShipShapeId { get; set; } = 3;
    public float Seed { get; set; }
    public int ScramStrength { get; set; }
    public float BubbleRadius { get; set; }
    public float HitFlash { get; set; }
    public bool IsDreadnought { get; set; }
    public bool IsAlien { get; set; }
    public bool IsGanker { get; set; }
    public bool IsWingman { get; set; }
    public bool IsPolice { get; set; }
    public string PoliceRole { get; set; } = "";
    public string GankerRole { get; set; } = ""; // "TACKLER", "BUBBLER", "DESTROYER"
    public string? NpcTargetEntityId { get; set; }
    public float PlayerDamageDealt { get; set; }
    public float NpcDamageDealt { get; set; }
    public float BubbleCooldown { get; set; }

    // Tactical NPC AI runtime state (not persisted)
    public EnemyRole Role { get; set; } = EnemyRole.Brawler;
    public DamageType WeaponDamageType { get; set; } = DamageType.Thermal;
    public float ArmorPenetration { get; set; } = 0.15f;
    public float SignatureRadius { get; set; } = 85f;
    public int AiState { get; set; } // 0=Intercept, 1=Flank, 2=AttackRun, 3=Evade, 4=Kite
    public float AiTimer { get; set; }
    public float AiStrafeDir { get; set; } = 1f;
    public float AiFireCooldown { get; set; } = 1.2f;
    public int AiBurstRemaining { get; set; }
    public float AiVertOffset { get; set; }
    public float HeadingYaw { get; set; }
    public float BankRoll { get; set; }
    public float TrafficGoalX { get; set; }
    public float TrafficGoalY { get; set; }
    public float TrafficGoalZ { get; set; }
    public bool IsTitanFreighter { get; set; }
    public bool IsTethered { get; set; }
    public float WarpVisualProgress { get; set; }
    public float RiftPhase { get; set; }
    public float WarpStartX { get; set; }
    public float WarpStartY { get; set; }
    public float WarpStartZ { get; set; }
    public float WarpDuration { get; set; } = 2.2f;
    public float AiLastHpRatio { get; set; } = 1f;
    public float LastVx { get; set; }
    public float LastVz { get; set; }
    public float TargetPaintedTimer { get; set; }
    public float TargetPaintStrength { get; set; }
    public float SensorDisruptedTimer { get; set; }
    public float SensorDisruptStrength { get; set; }
    public float EcmJammedTimer { get; set; }
    public bool IsFinalBossStructure { get; set; }
    public float EcmImmunityTimer { get; set; }
    public float EwarCooldown { get; set; } = 3.0f;
    public float RepairCooldown { get; set; } = 2.0f;

    public string RoleTag => !string.IsNullOrEmpty(GankerRole) ? GankerRole : Role switch
    {
        EnemyRole.Interceptor => "INT",
        EnemyRole.Skirmisher => "SKR",
        EnemyRole.Sniper => "SNP",
        EnemyRole.Brawler => "BRW",
        EnemyRole.Ewar => "EWAR",
        EnemyRole.Logistics => "LOGI",
        EnemyRole.Commander => "CMD",
        EnemyRole.Dreadnought => "DREAD",
        _ => ""
    };

    public float GetShieldResist(DamageType type) => (Role, type) switch
    {
        (EnemyRole.Skirmisher or EnemyRole.Sniper, DamageType.EM) => 0.10f,
        (EnemyRole.Skirmisher or EnemyRole.Sniper, DamageType.Explosive) => 0.35f,
        (EnemyRole.Brawler or EnemyRole.Commander, DamageType.EM) => 0.05f,
        (EnemyRole.Dreadnought, _) => 0.25f,
        (_, DamageType.EM) => 0.05f,
        (_, DamageType.Thermal) => 0.15f,
        (_, DamageType.Kinetic) => 0.20f,
        (_, DamageType.Explosive) => 0.28f,
        _ => 0.15f
    };

    public float GetArmorResist(DamageType type) => (Role, type) switch
    {
        (EnemyRole.Brawler or EnemyRole.Logistics or EnemyRole.Commander, DamageType.EM) => 0.38f,
        (EnemyRole.Brawler or EnemyRole.Logistics or EnemyRole.Commander, DamageType.Thermal) => 0.25f,
        (EnemyRole.Brawler or EnemyRole.Logistics or EnemyRole.Commander, DamageType.Kinetic) => 0.18f,
        (EnemyRole.Brawler or EnemyRole.Logistics or EnemyRole.Commander, DamageType.Explosive) => 0.12f,
        (EnemyRole.Dreadnought, _) => 0.35f,
        (_, DamageType.EM) => 0.30f,
        (_, DamageType.Thermal) => 0.20f,
        (_, DamageType.Kinetic) => 0.15f,
        (_, DamageType.Explosive) => 0.10f,
        _ => 0.18f
    };
}

public sealed class FittedModuleState
{
    public int SlotIndex { get; set; }
    public string ModuleId { get; set; } = "";
    public bool Active { get; set; }
    public float CycleProgress { get; set; }
    public string? TargetEntityId { get; set; }
}

public sealed class ActiveBeamVfx
{
    public string Id { get; set; } = "";
    public float FromX { get; set; }
    public float FromY { get; set; }
    public float FromZ { get; set; }
    public float ToX { get; set; }
    public float ToY { get; set; }
    public float ToZ { get; set; }
    public float R { get; set; }
    public float G { get; set; }
    public float B { get; set; }
    public float Width { get; set; }
    public bool IsMining { get; set; }
    public bool IsElectric { get; set; }
    public bool IsSwirl { get; set; }
    public float Ttl { get; set; }
}

public sealed class ExplosionVfx
{
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public float Radius { get; set; }
    public float R { get; set; }
    public float G { get; set; }
    public float B { get; set; }
    public float Age { get; set; }
    public float MaxAge { get; set; }
}

public sealed class FloatingTextVfx
{
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public string Text { get; set; } = "";
    public float R { get; set; } = 1f;
    public float G { get; set; } = 1f;
    public float B { get; set; } = 1f;
    public float Age { get; set; }
    public float MaxAge { get; set; } = 1.05f;
    public bool IsCrit { get; set; }
    public bool IsPlayerHit { get; set; }
}

public sealed class MissileVfx
{
    public float StartX { get; set; }
    public float StartY { get; set; }
    public float StartZ { get; set; }
    public float CtrlX { get; set; }
    public float CtrlY { get; set; }
    public float CtrlZ { get; set; }
    public float EndX { get; set; }
    public float EndY { get; set; }
    public float EndZ { get; set; }
    public string? TargetEntityId { get; set; }
    public float Age { get; set; }
    public float FlightDuration { get; set; } = 0.65f;
    public float R { get; set; } = 1.0f;
    public float G { get; set; } = 0.56f;
    public float B { get; set; } = 0.16f;
}

public sealed class MoonExtractorState
{
    public string MoonId { get; set; } = "";
    public string SystemId { get; set; } = "";
    public string MoonName { get; set; } = "";
    public MoonOreType OreType { get; set; }
    public float Richness { get; set; }
    public int Level { get; set; } = 1;
    public int StoredUnits { get; set; }
    public int MaxStorageUnits { get; set; } = 250;
    public long LastTickMs { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}

public sealed class ConqueredSystemState
{
    public string SystemId { get; set; } = "";
    public bool HasOutpost { get; set; }
    public int OreUpgradeLevel { get; set; }
    public int AnomalyUpgradeLevel { get; set; }
    public int DefenseLevel { get; set; }
    public long LastTaxMs { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}

public sealed class SkillTrainingState
{
    public SkillType Skill { get; set; }
    public int TargetLevel { get; set; }
    public long EndsAtMs { get; set; }
}

public sealed class ManufacturingJob
{
    public string Id { get; set; } = "";
    public string RecipeId { get; set; } = "";
    public int Quantity { get; set; } = 1;
    public long StartedAtMs { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public long EndsAtMs { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public bool Completed { get; set; }
}

public sealed class LoginBonusOffer
{
    public int DayStreak { get; set; }
    public long CreditsReward { get; set; }
    public Dictionary<MineralType, int> MineralsReward { get; set; } = new();
    public Dictionary<LootItemType, int> LootReward { get; set; } = new();
    public bool GrantsFreeInsurance { get; set; }
    public bool GrantsFrostbiteGift { get; set; }
    public string Summary { get; set; } = "";
}

public sealed class ReturningPlayerRewardNotice
{
    public List<string> SourceGameNames { get; set; } = new();
    public long TotalCreditsReward { get; set; }
    public List<string> ModuleIds { get; set; } = new();
    public List<string> Notes { get; set; } = new();
}

public sealed class OfflineProgressSummary
{
    public long ElapsedSeconds { get; set; }
    public double MinedOreM3 { get; set; }
    public string? MinedOreSummary { get; set; }
    public int RatsRepelled { get; set; }
    public long RatBountiesCr { get; set; }
    public bool RetreatedToCitadel { get; set; }
    public string? RetreatReason { get; set; }
    public int MoonOreUnits { get; set; }
    public int JobsCompleted { get; set; }
    public List<string> SkillsCompleted { get; set; } = new();
    public long SovTaxCr { get; set; }
}

public sealed class WealthStats
{
    public long LifetimeMiningCr { get; set; }
    public long LifetimeRattingCr { get; set; }
    public long LifetimeMoonCr { get; set; }
    public long LifetimeStashCr { get; set; }
    public long LifetimeConquestCr { get; set; }
    public long LifetimeIndustryCr { get; set; }
    public long SessionEarnedCr { get; set; }
    public long SessionStartMs { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public double TotalOreMinedM3 { get; set; }
    public int TotalRatsDestroyed { get; set; }
    public int TotalStashesCracked { get; set; }
    public int TotalLootDrops { get; set; }
}

public sealed class GameSettings
{
    public float HudScale { get; set; } = 1.0f;
    public bool Fullscreen { get; set; } = true;
    public bool VSync { get; set; } = true;
    public bool BloomEnabled { get; set; } = true;
    public float BloomIntensity { get; set; } = 0.72f;
    // AAA Post-Processing Pipeline Settings (Quality: 0=Off, 1=Low, 2=Medium, 3=High, 4=Ultra)
    public int PostProcessQuality { get; set; } = 3;
    public bool ChromaticAberrationEnabled { get; set; } = true;
    public float ChromaticAberrationIntensity { get; set; } = 0.28f;
    public bool VignetteEnabled { get; set; } = true;
    public float VignetteIntensity { get; set; } = 0.38f;
    public bool FilmGrainEnabled { get; set; } = true;
    public float FilmGrainIntensity { get; set; } = 0.18f;
    public bool ColorGradingEnabled { get; set; } = true;
    public int ColorGradingPreset { get; set; } = 0; // 0=Voidforge, 1=DeepSpace, 2=SolarAmber, 3=NeonSynth, 4=Neutral
    public float ColorGradingIntensity { get; set; } = 0.65f;
    public bool SsaoEnabled { get; set; } = true;
    public float SsaoIntensity { get; set; } = 0.55f;
    public bool MotionBlurEnabled { get; set; } = true;
    public float MotionBlurIntensity { get; set; } = 0.40f;
    public bool LensFlareEnabled { get; set; } = true;
    public float LensFlareIntensity { get; set; } = 0.55f;
    public bool DepthOfFieldEnabled { get; set; } = true;
    public float DepthOfFieldIntensity { get; set; } = 0.28f;
    public bool GodRaysEnabled { get; set; } = true;
    public float GodRaysIntensity { get; set; } = 0.55f;

    public void ApplyPostProcessPreset(int quality)
    {
        PostProcessQuality = Math.Clamp(quality, 0, 4);
        switch (PostProcessQuality)
        {
            case 0: // Off
                BloomEnabled = false;
                ChromaticAberrationEnabled = false;
                VignetteEnabled = false;
                FilmGrainEnabled = false;
                ColorGradingEnabled = false;
                SsaoEnabled = false;
                MotionBlurEnabled = false;
                LensFlareEnabled = false;
                DepthOfFieldEnabled = false;
                GodRaysEnabled = false;
                break;
            case 1: // Low
                BloomEnabled = true; BloomIntensity = 0.55f;
                ChromaticAberrationEnabled = false;
                VignetteEnabled = true; VignetteIntensity = 0.32f;
                FilmGrainEnabled = false;
                ColorGradingEnabled = true; ColorGradingIntensity = 0.55f;
                SsaoEnabled = false;
                MotionBlurEnabled = false;
                LensFlareEnabled = false;
                DepthOfFieldEnabled = false;
                GodRaysEnabled = false;
                break;
            case 2: // Medium
                BloomEnabled = true; BloomIntensity = 0.68f;
                ChromaticAberrationEnabled = true; ChromaticAberrationIntensity = 0.22f;
                VignetteEnabled = true; VignetteIntensity = 0.35f;
                FilmGrainEnabled = true; FilmGrainIntensity = 0.14f;
                ColorGradingEnabled = true; ColorGradingIntensity = 0.60f;
                SsaoEnabled = true; SsaoIntensity = 0.45f;
                MotionBlurEnabled = false;
                LensFlareEnabled = true; LensFlareIntensity = 0.45f;
                DepthOfFieldEnabled = false;
                GodRaysEnabled = true; GodRaysIntensity = 0.45f;
                break;
            case 3: // High
                BloomEnabled = true; BloomIntensity = 0.72f;
                ChromaticAberrationEnabled = true; ChromaticAberrationIntensity = 0.28f;
                VignetteEnabled = true; VignetteIntensity = 0.38f;
                FilmGrainEnabled = true; FilmGrainIntensity = 0.18f;
                ColorGradingEnabled = true; ColorGradingIntensity = 0.65f;
                SsaoEnabled = true; SsaoIntensity = 0.55f;
                MotionBlurEnabled = true; MotionBlurIntensity = 0.40f;
                LensFlareEnabled = true; LensFlareIntensity = 0.55f;
                DepthOfFieldEnabled = true; DepthOfFieldIntensity = 0.28f;
                GodRaysEnabled = true; GodRaysIntensity = 0.55f;
                break;
            case 4: // Ultra
                BloomEnabled = true; BloomIntensity = 0.85f;
                ChromaticAberrationEnabled = true; ChromaticAberrationIntensity = 0.34f;
                VignetteEnabled = true; VignetteIntensity = 0.42f;
                FilmGrainEnabled = true; FilmGrainIntensity = 0.20f;
                ColorGradingEnabled = true; ColorGradingIntensity = 0.75f;
                SsaoEnabled = true; SsaoIntensity = 0.70f;
                MotionBlurEnabled = true; MotionBlurIntensity = 0.52f;
                LensFlareEnabled = true; LensFlareIntensity = 0.72f;
                DepthOfFieldEnabled = true; DepthOfFieldIntensity = 0.36f;
                GodRaysEnabled = true; GodRaysIntensity = 0.72f;
                break;
        }
    }
    public int MsaaSamples { get; set; } = 4;
    public float RenderScale { get; set; } = 1.0f; // Internal 3D resolution scale; HUD remains native resolution.
    public bool AdaptivePerformance { get; set; } = true;
    public float EdgeSharpening { get; set; } = 0.35f; // Edge-adaptive final-pass spatial sharpening (0.0..1.0).
    public bool AutoMineNext { get; set; } = true;
    public float OrbitRangeKm { get; set; } = 10f;
    public bool AmbientMusicEnabled { get; set; } = true;
    public float AmbientMusicVolume { get; set; } = 0.12f; // Very low by default (12%)
    public bool SfxEnabled { get; set; } = true;
    public bool ChatSoundEnabled { get; set; } = true;
    public float SfxVolume { get; set; } = 0.18f; // Distant vacuum SFX volume (18% default)
    public bool AutoTrainSkills { get; set; } = false;
    public long SkillReserveCredits { get; set; } = 1_000_000L; // Credit buffer kept before auto-training pulls funds (0..9B)
    public int WindowLeft { get; set; } = 120;
    public int WindowTop { get; set; } = 80;
    public int WindowWidth { get; set; } = 1120;
    public int WindowHeight { get; set; } = 640;
    public bool WindowMaximized { get; set; }
    public string SyncServerUrl { get; set; } = "";
    public string SyncProfileId { get; set; } = "default";
    public string SyncKey { get; set; } = "";
    public bool AutoSyncEnabled { get; set; } = true;
    public string DeviceId { get; set; } = "";
    public string GameJoltUsername { get; set; } = "";
    public string GameJoltToken { get; set; } = "";
    public string GameJoltPrivateKey { get; set; } = "";
}

public sealed class CombatLogEntry
{
    public long TimestampMs { get; set; }
    public string Message { get; set; } = "";
    public uint ColorHex { get; set; } = 0xFFF4F4F5;
}

public sealed class NpcTradeOffer
{
    public string Id { get; set; } = "";
    public string TraderName { get; set; } = "";
    public string TraderRole { get; set; } = "";
    public bool IsShip { get; set; }
    public string ItemId { get; set; } = "";
    public string BaseModuleId { get; set; } = "";
    public string ShipId { get; set; } = "";
    public BlackMarketTier Tier { get; set; } = BlackMarketTier.Normal;
    public string OriginTag { get; set; } = "";
    public long BasePrice { get; set; }
    public int DiscountPct { get; set; }
    public int TradeInBonusPct { get; set; }
    public int BarterAttemptsLeft { get; set; } = 3;
    public bool BarterLocked { get; set; }
    public bool Sold { get; set; }

    public long FinalPrice => Math.Max(1L, (long)(BasePrice * (1.0 - Math.Clamp(DiscountPct, 0, 65) / 100.0)));
}

public sealed class ShipLeaseState
{
    public string ShipId { get; set; } = "";
    public string LesseeName { get; set; } = "";
    public long StartedAtMs { get; set; }
    public long EndsAtMs { get; set; }
    public long RatePerHourCr { get; set; }
    public long AccruedCr { get; set; }
    public long LastTickMs { get; set; }
}

public sealed record ForemanTierDef(
    string Id,
    string Title,
    string Description,
    long HireCostCr,
    long UpkeepPerMinuteCr,
    int UnitsPerMinute,
    OreType DefaultOre
);

public static class ForemanCatalog
{
    public static readonly IReadOnlyList<ForemanTierDef> Tiers = new List<ForemanTierDef>
    {
        new("foreman_skiff", "Belt Foreman & Skiff Crew",
            "Veteran belt foreman running 4 autonomous mining skiffs. Deposits ore directly into your station hangar.",
            2_500_000L, 15_000L, 180, OreType.Veldite),
        new("foreman_barge", "Deep-Core Foreman & Barge Wing",
            "Heavy industrial foreman commanding a 6-barge strip-mining wing for mid-tier border ores.",
            18_000_000L, 90_000L, 650, OreType.Jaspirite),
        new("foreman_exhumer", "Abyssal Foreman & Exhumer Fleet",
            "Elite Void-Sec mining foreman with armed escort drones and high-yield exhumer rigs.",
            85_000_000L, 380_000L, 2_200, OreType.Bistorite),
        new("foreman_capital", "Sovereign Chief Foreman & Capital Rig",
            "Massive corporate extraction operation led by a Chief Foreman. Industrial-scale automated ore harvesting.",
            350_000_000L, 1_400_000L, 7_500, OreType.Mercoxium),
    };

    public static readonly IReadOnlyDictionary<string, ForemanTierDef> ById =
        Tiers.ToDictionary(t => t.Id);
}

public sealed class HiredForemanCrew
{
    public string Id { get; set; } = "";
    public string TierId { get; set; } = "";
    public string ForemanName { get; set; } = "";
    public string CrewTitle { get; set; } = "";
    public string SystemId { get; set; } = "helios_prime";
    public OreType TargetOre { get; set; } = OreType.Veldite;
    public bool Active { get; set; } = true;
    public int UnitsPerMinute { get; set; } = 180;
    public long UpkeepPerMinuteCr { get; set; } = 15_000L;
    public long TotalUnitsMined { get; set; }
    public long LastTickMs { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public double PartialUnitCarry { get; set; }
}

public sealed class GameState
{
    public GameplayMode GameplayMode { get; set; } = GameplayMode.Normal;
    public long Credits { get; set; } = 5_000L;
    public string CurrentSystemId { get; set; } = "helios_prime";
    public string HomeCitadelSystemId { get; set; } = "helios_prime";
    public string CurrentSiteId { get; set; } = "station_helios_prime";
    public string CurrentSiteName { get; set; } = "Helios Prime Starforge";
    public string ActiveShipId { get; set; } = "barge_frostbite";
    public HashSet<string> OwnedShipIds { get; set; } = new() { "barge_frostbite", "corvette_drifter" };
    public List<string> OwnedModuleIds { get; set; } = new();
    public Dictionary<string, List<string>> ShipFittings { get; set; } = new()
    {
        ["barge_frostbite"] = GameCatalog.ShipById["barge_frostbite"].DefaultModules.ToList(),
        ["corvette_drifter"] = GameCatalog.ShipById["corvette_drifter"].DefaultModules.ToList()
    };
    public List<FittedModuleState> Modules { get; set; } = new();
    public bool DronesDeployed { get; set; } = true;

    // Live ship telemetry
    public FlightMode FlightMode { get; set; } = FlightMode.Docked;
    public float ShipX { get; set; }
    public float ShipY { get; set; }
    public float ShipZ { get; set; }
    public float ShipYaw { get; set; }
    public float ShipPitch { get; set; }
    public float ShipRoll { get; set; }
    public float ShipSpeedMs { get; set; }
    public float MoveTargetX { get; set; }
    public float MoveTargetZ { get; set; }
    public float MovePingAge { get; set; } = -1f;
    public float Shield { get; set; } = 220f;
    public float MaxShield { get; set; } = 220f;
    public float Armor { get; set; } = 180f;
    public float MaxArmor { get; set; } = 180f;
    public float Hull { get; set; } = 160f;
    public float MaxHull { get; set; } = 160f;
    public float Capacitor { get; set; } = 140f;
    public float MaxCapacitor { get; set; } = 140f;
    public float ShieldHitFlash { get; set; }

    // Warp & Autopilot
    public float AlignProgress { get; set; }
    public float WarpProgress { get; set; }
    public float WarpDistanceTotalAu { get; set; }
    public float WarpDistanceRemainingAu { get; set; }
    public float WarpCurrentSpeedAu { get; set; }
    public float WarpHeadingYaw { get; set; }
    public float WarpElapsedSec { get; set; }
    public float WarpTotalSec { get; set; }
    public float WarpDepartureOffset { get; set; }
    public float WarpArrivalOffset { get; set; }
    public bool WarpDestinationLoaded { get; set; }
    public float WarpLandingRangeKm { get; set; }
    public string? WarpTargetSiteId { get; set; }
    public string? WarpTargetSiteName { get; set; }
    public float JumpProgress { get; set; }
    public float JumpGateOffset { get; set; }
    public bool JumpDestinationLoaded { get; set; }
    public float JumpStartX { get; set; }
    public float JumpStartY { get; set; }
    public float JumpStartZ { get; set; }
    public float JumpGateX { get; set; }
    public float JumpGateY { get; set; }
    public float JumpGateZ { get; set; }
    public string? JumpTargetSystemId { get; set; }
    public string? JumpTargetSystemName { get; set; }
    public string? PendingInteractEntityId { get; set; }
    public bool AutoDockOnArrival { get; set; }
    public List<string> AutopilotRoute { get; set; } = new();
    public bool AutopilotActive { get; set; }
    public float SitePlanetOffsetX { get; set; }
    public float SitePlanetOffsetZ { get; set; }

    // Safety, Cloak & Interdiction
    public float GateCloakRemainingSec { get; set; }
    public bool IsInCitadelTether { get; set; }
    public int WarpScrambleStrength { get; set; }
    public bool InWarpBubble { get; set; }
    public string? DangerAlertText { get; set; }

    // Electronic Warfare & Countermeasures (runtime only)
    [System.Text.Json.Serialization.JsonIgnore] public float PlayerTargetPaintedTimer { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public float PlayerTargetPaintStrength { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public float PlayerSensorDisruptedTimer { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public float PlayerSensorDisruptStrength { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public float PlayerEcmJammedTimer { get; set; }
    // Final Boss Arena state (Stationary Structure + 5-min wave survival + massive inescapable forcefield)
    [System.Text.Json.Serialization.JsonIgnore] public bool FinalBossArenaActive { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public float FinalBossWaveTimer { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public float FinalBossSpawnCooldown { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public float FinalBossForcefieldRadius { get; set; } = 140f;
    [System.Text.Json.Serialization.JsonIgnore] public float FinalBossCenterX { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public float FinalBossCenterY { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public float FinalBossCenterZ { get; set; } = -16f;
    [System.Text.Json.Serialization.JsonIgnore] public int FinalBossWavesSpawned { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public bool FinalBossWebbed { get; set; }
    public bool FinalBossDefeated { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public float PlayerEcmImmunityTimer { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public float PlayerEccmActiveTimer { get; set; }

    // Targeting & Scanning
    public string? SelectedEntityId { get; set; }
    public List<string> LockedEntityIds { get; set; } = new();
    public float ScanWaveProgress { get; set; } = -1f;

    // Space contents
    public List<WarpSite> WarpSites { get; set; } = new();
    public List<SpaceEntity> Entities { get; set; } = new();
    public List<ActiveBeamVfx> Beams { get; set; } = new();
    public List<ExplosionVfx> Explosions { get; set; } = new();
    public List<FloatingTextVfx> FloatingTexts { get; set; } = new();
    public List<MissileVfx> Missiles { get; set; } = new();
    public float CameraShakeIntensity { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public int NpcWarpInSfxCounter { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public int NpcWarpOutSfxCounter { get; set; }

    // Inventory
    public Dictionary<OreType, int> OreHold { get; set; } = new();
    public Dictionary<MoonOreType, int> MoonHold { get; set; } = new();
    public Dictionary<LootItemType, int> LootHold { get; set; } = new();
    public Dictionary<OreType, int> HangarOres { get; set; } = new();
    public Dictionary<MineralType, int> HangarMinerals { get; set; } = new();
    public Dictionary<MoonOreType, int> HangarMoonOres { get; set; } = new();
    public Dictionary<LootItemType, int> HangarLoot { get; set; } = new();
    public Dictionary<string, StationHangarStorage> StationHangars { get; set; } = new();
    public FreighterHaulJob? ActiveFreighterHaul { get; set; }
    public Dictionary<MineralType, int> MineralHold { get; set; } = new();
    [System.Text.Json.Serialization.JsonIgnore] public bool JumpPortalMapMode { get; set; }

    // Progression
    public Dictionary<SkillType, int> SkillLevels { get; set; } =
        Enum.GetValues<SkillType>().ToDictionary(s => s, s => s is
            SkillType.FrigatePiloting or
            SkillType.IndustrialPiloting or
            SkillType.CruiserPiloting or
            SkillType.BattleshipPiloting or
            SkillType.CapitalPiloting or
            SkillType.StripMining or
            SkillType.MoonHarvesting or
            SkillType.Sovereignty ? 0 : 1);
    public List<SkillTrainingState> ActiveTrainings { get; set; } = new();
    public List<ManufacturingJob> ManufacturingJobs { get; set; } = new();
    public HashSet<string> ScannedMoonIds { get; set; } = new();
    public HashSet<string> DiscoveredSiteIds { get; set; } = new();
    public Dictionary<string, MoonExtractorState> MoonExtractors { get; set; } = new();
    public Dictionary<string, ConqueredSystemState> ConqueredSystems { get; set; } = new();
    public Dictionary<string, int> RegionStandings { get; set; } = new();
    public bool HasSeenPoliceStandingJumpWarning { get; set; } = false;

    // Player Profile Portrait (0..3 Male, 4..7 Female) & Contract Wingman (1 active max)
    public int PlayerPortraitId { get; set; } = 0;
    public bool WingmanHired { get; set; } = false;
    public string WingmanGender { get; set; } = "Female";
    public string WingmanName { get; set; } = "Sera Vance";
    public int WingmanPortraitId { get; set; } = 4;
    public int WingmanLoyaltyRank { get; set; } = 1;
    public int WingmanRunsCompleted { get; set; } = 0;
    public long WingmanRunStartCredits { get; set; } = 0;
    public long WingmanTotalPaidCr { get; set; } = 0;

    public double WingmanCutRate => WingmanHired ? Math.Max(0.05, 0.085 - WingmanLoyaltyRank * 0.003) : 0.0;
    public double WingmanBonusMultiplier => WingmanHired ? (1.0 + 0.10 + WingmanLoyaltyRank * 0.02) : 1.0;

    [System.Text.Json.Serialization.JsonIgnore] public string? PendingPoliceWarningSystemId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public string? PendingPoliceWarningRegion { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public int PendingPoliceWarningStanding { get; set; }

    public int GetRegionStanding(string? region = null)
    {
        string r = region ?? CurrentSystem.Region;
        return RegionStandings.TryGetValue(r, out int val) ? Math.Clamp(val, -5, 5) : 5;
    }

    public long GetRegionalBountyCost(string? region = null)
    {
        int st = GetRegionStanding(region);
        return st < 0 ? Math.Abs(st) * 2_000_000L : 0L;
    }
    public List<AgentContract> Contracts { get; set; } = new();
    public int CompletedContractsCount { get; set; }
    public int ContractStreak { get; set; }
    public float AgentStanding { get; set; }

    public string AgentRankTitle => AgentStanding switch
    {
        >= 12.0f => "Void Legend",
        >= 7.5f => "Syndicate Ace",
        >= 4.5f => "Vanguard",
        >= 2.0f => "Operative",
        >= 0.75f => "Contractor",
        _ => "Freelancer"
    };

    public double ContractStreakMultiplier => 1.0 + Math.Min(10, ContractStreak) * 0.10;

    // Dock Trade, Ship Leasing & Mining Foremen
    public List<NpcTradeOffer> DockTradeOffers { get; set; } = new();
    public string DockTradeSystemId { get; set; } = "";
    public string DockTradeShipId { get; set; } = "";
    public long DockTradeLastRefreshMs { get; set; }
    public string? SelectedTradeOfferId { get; set; }
    public Dictionary<string, ShipLeaseState> LeasedShips { get; set; } = new();
    public List<HiredForemanCrew> HiredForemen { get; set; } = new();

    // Offline / AFK Field Persistence
    public bool AfkMiningActive { get; set; }
    public long LastActiveAtMs { get; set; }
    public OfflineProgressSummary? OfflineSummary { get; set; }

    // Insurance, Login Bonus, Mining Ambush & Alien Space
    public HashSet<string> InsuredShipIds { get; set; } = new() { "barge_frostbite", "corvette_drifter" };
    public bool AutoInsureShips { get; set; } = true;
    public string LastLoginBonusDate { get; set; } = "";
    public int LoginStreakDays { get; set; }
    public int MiningTripsUntilAmbush { get; set; } = 28;
    public bool InAlienSpace { get; set; }
    public int AnomalyWaveNumber { get; set; } = 1;
    public int AnomalyMaxWaves { get; set; } = 3;
    public int AlienWaveNumber { get; set; }
    public string? ReturnSystemId { get; set; }
    public string? ReturnSiteId { get; set; }
    public LoginBonusOffer? PendingLoginBonus { get; set; }
    public HashSet<string> ClaimedVeteranRewardIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    [System.Text.Json.Serialization.JsonIgnore] public ReturningPlayerRewardNotice? PendingVeteranReward { get; set; }
    public bool ShowAlienWarningModal { get; set; }
    public bool FriendlyFireWarningAccepted { get; set; }
    public bool ShowFriendlyFireWarningModal { get; set; }
    public int PendingFriendlyFireSlotIndex { get; set; } = -1;
    public string? PendingFriendlyFireTargetId { get; set; }
    public string? PendingFriendlyFireTargetName { get; set; }
    public bool ShowLoginScreen { get; set; }

    // Wealth, Logs, UI
    public WealthStats Wealth { get; set; } = new();
    public GameSettings Settings { get; set; } = new();
    public List<CombatLogEntry> Logs { get; set; } = new();
    public ActiveOverlay ActiveOverlay { get; set; } = ActiveOverlay.None;
    public bool HasWonGame { get; set; } = false;
    public string? StatusToast { get; set; }
    public float StatusToastTtl { get; set; }
    public HashSet<string> UnlockedTrophyIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    [System.Text.Json.Serialization.JsonIgnore] public string? TrophyToastTitle { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public TrophyDifficulty TrophyToastDifficulty { get; set; } = TrophyDifficulty.Bronze;
    [System.Text.Json.Serialization.JsonIgnore] public float TrophyToastTtl { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public string GameJoltStatusText { get; set; } = "Not signed in";
    [System.Text.Json.Serialization.JsonIgnore] public bool GameJoltConnected { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public string GameJoltSelectedBoardId { get; set; } = "net_worth";
    [System.Text.Json.Serialization.JsonIgnore] public List<ScoreboardEntry> GameJoltScores { get; set; } = new();
    [System.Text.Json.Serialization.JsonIgnore] public bool GameJoltScoresLoading { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public string GameJoltScoresStatus { get; set; } = "";
    public long SaveUpdatedAtMs { get; set; }
    public int SyncRevision { get; set; }
    public string SyncStatusText { get; set; } = "Not configured";
    public bool IsSyncing { get; set; }
    public long LastSyncedAtMs { get; set; }

    public ShipDef ActiveShip => GameCatalog.ShipById.TryGetValue(ActiveShipId, out var s) ? s : GameCatalog.Ships[0];
    public StarSystemDef CurrentSystem => GalaxyMap.SystemById.TryGetValue(CurrentSystemId, out var s) ? s : GalaxyMap.Systems[0];

    public double IncomeMultiplier => GameplayMode switch
    {
        GameplayMode.Easy => 1.5,
        GameplayMode.Normal => 1.0,
        GameplayMode.Hard => 0.6,
        GameplayMode.Survivor => 0.35,
        _ => 1.0
    };

    public double ReplacementCostMultiplier => GameplayMode switch
    {
        GameplayMode.Easy => 0.5,
        GameplayMode.Normal => 1.0,
        GameplayMode.Hard => 1.5,
        GameplayMode.Survivor => 2.0,
        _ => 1.0
    };

    public bool IsAfkProtected => GameplayMode == GameplayMode.Easy;

    public int MaxConcurrentSkillTrainings() =>
        Math.Clamp(SkillLevels.GetValueOrDefault(SkillType.NeuralMultitasking, 1), 1, 5);

    public int MaxManufacturingSlots() =>
        Math.Clamp(SkillLevels.GetValueOrDefault(SkillType.Manufacturing, 1), 1, 5);

    public double ManufacturingValueMultiplier() =>
        1.0 + (SkillLevels.GetValueOrDefault(SkillType.Manufacturing, 1) - 1) * 0.10;

    public double ManufacturingTimeMultiplier() =>
        Math.Max(0.55, 1.0 - (SkillLevels.GetValueOrDefault(SkillType.Manufacturing, 1) - 1) * 0.10);

    public float BeltAfkDefensePower()
    {
        if (!DronesDeployed || ActiveShip.DroneBandwidth <= 0) return 0f;
        float droneSkill = 1f + (SkillLevels.GetValueOrDefault(SkillType.DroneOps, 1) - 1) * 0.10f;
        float shieldSkill = 1f + (SkillLevels.GetValueOrDefault(SkillType.ShieldOps, 1) - 1) * 0.08f;
        float armorSkill = 1f + (SkillLevels.GetValueOrDefault(SkillType.ArmorOps, 1) - 1) * 0.08f;
        float droneDps = (26f * ActiveShip.DroneBandwidth * droneSkill) / 2.2f;
        double repSustain = 0.0;
        foreach (var m in Modules)
        {
            if (!GameCatalog.ModuleById.TryGetValue(m.ModuleId, out var d)) continue;
            if (d.Category == ModuleCategory.ShieldBooster)
                repSustain += (d.PowerValue * shieldSkill) / Math.Max(1f, d.CycleSeconds);
            else if (d.Category == ModuleCategory.ArmorRepairer)
                repSustain += (d.PowerValue * armorSkill) / Math.Max(1f, d.CycleSeconds);
        }
        float hullBuffer = (MaxShield + MaxArmor) / 260f;
        return droneDps * 1.15f + (float)repSustain * 0.35f + hullBuffer;
    }

    public float BeltAfkThreatRequired(double? security = null)
    {
        double sec = security ?? CurrentSystem.Security;
        int sovDef = ConqueredSystems.TryGetValue(CurrentSystemId, out var c) ? c.DefenseLevel : 0;
        float b = sec >= 0.5 ? 20f : sec >= 0.1 ? 55f : sec >= -0.5 ? 130f : 220f;
        return Math.Max(10f, b * (1f - sovDef * 0.15f));
    }

    public bool HasMiningModuleFitted() => Modules.Any(m =>
        GameCatalog.ModuleById.TryGetValue(m.ModuleId, out var d) &&
        (d.Category == ModuleCategory.MiningLaser || d.Category == ModuleCategory.StripMiner));

    public double OreHoldUsedM3()
    {
        double oreM3 = OreHold.Sum(kv => ResourceCatalog.Ore(kv.Key).VolumeM3 * kv.Value);
        double moonM3 = MoonHold.Sum(kv => ResourceCatalog.MoonOre(kv.Key).VolumeM3 * kv.Value);
        double lootM3 = LootHold.Values.Sum() * 2.0;
        return oreM3 + moonM3 + lootM3;
    }

    public double OreHoldCapacityM3()
    {
        int lvl = SkillLevels.GetValueOrDefault(SkillType.OreCompression, 1);
        return ActiveShip.OreHoldM3 * (1.0 + (lvl - 1) * 0.08);
    }

    public int PlayerWarpStability()
    {
        int modStab = Modules.Sum(m =>
            GameCatalog.ModuleById.TryGetValue(m.ModuleId, out var d) && d.Category == ModuleCategory.WarpStabilizer
                ? (int)d.PowerValue : 0);
        return ActiveShip.BaseWarpStability + modStab;
    }

    public long EstimateCargoValue()
    {
        double mult = CurrentSystem.MarketPriceMultiplier;
        long oreVal = OreHold.Sum(kv => (long)(ResourceCatalog.Ore(kv.Key).BasePrice * kv.Value * mult));
        long moonVal = MoonHold.Sum(kv => (long)(ResourceCatalog.MoonOre(kv.Key).BasePrice * kv.Value * mult));
        long lootVal = LootHold.Sum(kv => (long)(ResourceCatalog.Loot(kv.Key).BasePrice * kv.Value * mult));
        return oreVal + moonVal + lootVal;
    }

    public long EstimateHangarValue()
    {
        long oreVal = HangarOres.Sum(kv => ResourceCatalog.Ore(kv.Key).BasePrice * kv.Value);
        long minVal = HangarMinerals.Sum(kv => ResourceCatalog.Mineral(kv.Key).BasePrice * kv.Value);
        long moonVal = HangarMoonOres.Sum(kv => ResourceCatalog.MoonOre(kv.Key).BasePrice * kv.Value);
        long lootVal = HangarLoot.Sum(kv => ResourceCatalog.Loot(kv.Key).BasePrice * kv.Value);
        return oreVal + minVal + moonVal + lootVal;
    }

    public long EstimateNetWorth()
    {
        long shipsVal = OwnedShipIds.Sum(id => GameCatalog.ShipById.TryGetValue(id, out var s) ? s.Price : 0L);
        long extractorsVal = MoonExtractors.Values.Sum(e => 500_000L * e.Level);
        long sovVal = ConqueredSystems.Values.Sum(c =>
            5_000_000L + (c.HasOutpost ? 12_000_000L : 0L) + (c.OreUpgradeLevel + c.AnomalyUpgradeLevel + c.DefenseLevel) * 4_000_000L);
        return Credits + EstimateCargoValue() + EstimateHangarValue() + shipsVal + extractorsVal + sovVal;
    }
}

public sealed class StationHangarStorage
{
    public Dictionary<OreType, int> Ores { get; set; } = new();
    public Dictionary<MineralType, int> Minerals { get; set; } = new();
    public Dictionary<MoonOreType, int> MoonOres { get; set; } = new();
    public Dictionary<LootItemType, int> Loot { get; set; } = new();

    public bool IsEmpty() =>
        !Ores.Values.Any(v => v > 0) &&
        !Minerals.Values.Any(v => v > 0) &&
        !MoonOres.Values.Any(v => v > 0) &&
        !Loot.Values.Any(v => v > 0);

    public long EstimateValue() =>
        Ores.Sum(kv => ResourceCatalog.Ore(kv.Key).BasePrice * kv.Value) +
        Minerals.Sum(kv => ResourceCatalog.Mineral(kv.Key).BasePrice * kv.Value) +
        MoonOres.Sum(kv => ResourceCatalog.MoonOre(kv.Key).BasePrice * kv.Value) +
        Loot.Sum(kv => ResourceCatalog.Loot(kv.Key).BasePrice * kv.Value);

    public int TotalUnits() =>
        Ores.Values.Sum() + Minerals.Values.Sum() + MoonOres.Values.Sum() + Loot.Values.Sum();
}

public enum StationItemCategory
{
    Ore = 0,
    Mineral = 1,
    MoonOre = 2,
    Loot = 3
}

public readonly record struct StationItemKey(string SystemId, StationItemCategory Category, int EnumId);

public sealed class FreighterHaulJob
{
    public string FromSystemId { get; set; } = "";
    public string FromLabel { get; set; } = "";
    public string ToSystemId { get; set; } = "";
    public int Hops { get; set; }
    public long StartedAtMs { get; set; }
    public long EndsAtMs { get; set; }
    public StationHangarStorage Cargo { get; set; } = new();
}
