using System;
using System.Collections.Generic;

namespace AtsHelper
{
    public class GoodInfo
    {
        public string Id { get; set; }
        public string ShortId { get; set; }
        public string ZhName { get; set; }
        public string EnName { get; set; }
        public string Category { get; set; }
        public string CategoryZh { get; set; }
        public string CategoryEn { get; set; }
        public bool Eatable { get; set; }
        public double EatingFullness { get; set; }
        public bool CanBeBurned { get; set; }
        public double BurningTime { get; set; }
        public double SellValue { get; set; }
        public double BuyValue { get; set; }
        public int Order { get; set; }
        public List<string> Tags { get; set; }
        public string DescZh { get; set; }
        public string DescEn { get; set; }

        public string DisplayName { get { return Loc.Pick(ZhName, EnName); } }
        public string DisplayCategory { get { return Loc.Pick(CategoryZh, CategoryEn); } }
        public string DisplayDesc { get { return Loc.Pick(DescZh, DescEn); } }

        public GoodInfo()
        {
            Tags = new List<string>();
        }
    }

    public class NeedInfo
    {
        public string Id { get; set; }
        public string ZhName { get; set; }
        public string EnName { get; set; }
        public string Category { get; set; }
        public string CategoryZh { get; set; }
        public string CategoryEn { get; set; }
        public bool SolveHunger { get; set; }
        public bool IsHouseBased { get; set; }
        public string GoodId { get; set; }
        public int ResolveBonus { get; set; }
        public bool RequiresInstitution { get; set; }
        public int Order { get; set; }

        public string DisplayName { get { return Loc.Pick(ZhName, EnName); } }
        public string DisplayCategory { get { return Loc.Pick(CategoryZh, CategoryEn); } }
    }

    public class RaceCharInfo
    {
        public string TagId { get; set; }
        public string TagZh { get; set; }
        public string TagEn { get; set; }
        public string BonusType { get; set; }
        public string BonusDesc { get; set; }
        public string BonusDescEn { get; set; }

        public string DisplayTag { get { return Loc.Pick(TagZh, TagEn); } }
        public string DisplayBonusDesc { get { return Loc.Pick(BonusDesc, BonusDescEn); } }
    }

    public class RaceInfo
    {
        public string Id { get; set; }
        public string ZhName { get; set; }
        public string EnName { get; set; }
        public string ShortDescZh { get; set; }
        public string ShortDescEn { get; set; }
        public string PassiveDescZh { get; set; }
        public string PassiveDescEn { get; set; }
        public string ResilienceZh { get; set; }
        public string ResilienceEn { get; set; }
        public string RevealDescZh { get; set; }
        public string RevealDescEn { get; set; }
        public string FirekeeperZh { get; set; }
        public string FirekeeperEn { get; set; }

        public string DisplayName { get { return Loc.Pick(ZhName, EnName); } }
        public string DisplayShortDesc { get { return Loc.Pick(ShortDescZh, ShortDescEn); } }
        public string DisplayPassiveDesc { get { return Loc.Pick(PassiveDescZh, PassiveDescEn); } }
        public string DisplayResilience { get { return Loc.Pick(ResilienceZh, ResilienceEn); } }
        public string DisplayRevealDesc { get { return Loc.Pick(RevealDescZh, RevealDescEn); } }
        public string DisplayFirekeeper { get { return Loc.Pick(FirekeeperZh, FirekeeperEn); } }
        public double InitialResolve { get; set; }
        public double ResolveThresholdStart { get; set; }
        public double ResolveThresholdMax { get; set; }
        public double ThresholdIncrease { get; set; }
        public double NeedsInterval { get; set; }
        public int HungerTolerance { get; set; }
        public int Order { get; set; }
        public List<NeedInfo> Needs { get; set; }
        public List<RaceCharInfo> Characteristics { get; set; }
        public List<string> RacialBuildings { get; set; }

        public RaceInfo()
        {
            Needs = new List<NeedInfo>();
            Characteristics = new List<RaceCharInfo>();
            RacialBuildings = new List<string>();
            ResolveThresholdMax = 50.0;
        }
    }

    public class BuildingTagInfo
    {
        public string Id { get; set; }
        public string ZhName { get; set; }
        public string EnName { get; set; }
        public string Tooltip { get; set; }
        public string TooltipEn { get; set; }
        public bool Visible { get; set; }

        public string DisplayName { get { return Loc.Pick(ZhName, EnName); } }
        public string DisplayTooltip { get { return Loc.Pick(Tooltip, TooltipEn); } }
    }

    public class GoodAmount
    {
        public string GoodId { get; set; }
        public int Amount { get; set; }
    }

    public class GoodChance
    {
        public string GoodId { get; set; }
        public int Amount { get; set; }
        public double Chance { get; set; }
    }

    public class RecipeInfo
    {
        public string Id { get; set; }
        public int GradeLevel { get; set; }
        public int Stars { get; set; }
        public string OutputGoodId { get; set; }
        public int OutputAmount { get; set; }
        public double ProductionTime { get; set; }
        public List<List<GoodAmount>> InputSlots { get; set; }
        public List<GoodChance> ExtraGoods { get; set; }
        public List<string> Tags { get; set; }

        public RecipeInfo()
        {
            InputSlots = new List<List<GoodAmount>>();
            ExtraGoods = new List<GoodChance>();
            Tags = new List<string>();
        }
    }

    public class ServedNeedInfo
    {
        public string Id { get; set; }
        public string NeedId { get; set; }
        public string NeedZh { get; set; }
        public string NeedEn { get; set; }
        public bool IsGoodConsumed { get; set; }
        public List<GoodAmount> RequiredGoods { get; set; }

        public string DisplayNeed { get { return Loc.Pick(NeedZh, NeedEn); } }

        public ServedNeedInfo()
        {
            RequiredGoods = new List<GoodAmount>();
        }
    }

    public class BuildingInfo
    {
        public string Id { get; set; }
        public string Kind { get; set; } // Workshop, Camp, GathererHut, Farm, Mine, FishingHut, RainCatcher, Institution, House, BlightPost, Extractor, Collector
        public string ZhName { get; set; }
        public string EnName { get; set; }
        public string CategoryZh { get; set; }
        public string CategoryEn { get; set; }
        public string DescZh { get; set; }
        public string DescEn { get; set; }

        public string DisplayName { get { return Loc.Pick(ZhName, EnName); } }
        public string DisplayCategory { get { return Loc.Pick(CategoryZh, CategoryEn); } }
        public string DisplayDesc { get { return Loc.Pick(DescZh, DescEn); } }
        public bool IsActive { get; set; }
        public bool CanBePicked { get; set; }
        public bool InitiallyEssential { get; set; }
        public string Replaces { get; set; }
        public List<GoodAmount> ConstructionCosts { get; set; }
        public List<string> Tags { get; set; }
        public int WorkplacesCount { get; set; }
        public string RainpunkWater { get; set; }
        public bool RequiresFertileSoil { get; set; }
        public bool RequiresSpring { get; set; }
        public List<RecipeInfo> Recipes { get; set; }
        public List<RecipeInfo> GatherRecipes { get; set; }
        public List<ServedNeedInfo> ServedNeeds { get; set; }
        public List<string> HousingRaces { get; set; }
        public int HousingPlaces { get; set; }
        public List<string> ActiveEffectsIds { get; set; }

        public BuildingInfo()
        {
            ConstructionCosts = new List<GoodAmount>();
            Tags = new List<string>();
            Recipes = new List<RecipeInfo>();
            GatherRecipes = new List<RecipeInfo>();
            ServedNeeds = new List<ServedNeedInfo>();
            HousingRaces = new List<string>();
            ActiveEffectsIds = new List<string>();
        }

        public bool IsFallbackStarter()
        {
            return Id == "Crude Workstation"
                || Id == "Makeshift Post"
                || Id == "Field Kitchen"
                || Id == "Blight Post"
                || Id.StartsWith("Primitive ");
        }

        public string KindZh
        {
            get
            {
                if (Kind == "Workshop") return "工坊";
                if (Kind == "Camp") return "营地";
                if (Kind == "GathererHut") return "采集营地";
                if (Kind == "Farm") return "农场";
                if (Kind == "Mine") return "矿井";
                if (Kind == "FishingHut") return "渔场";
                if (Kind == "RainCatcher") return "集雨器";
                if (Kind == "Institution") return "服务建筑";
                if (Kind == "House") return "住房";
                if (Kind == "BlightPost") return "防疫设施";
                if (Kind == "Extractor") return "间歇泉泵";
                if (Kind == "Collector") return "收集器";
                return Kind;
            }
        }

        public string KindEn
        {
            get
            {
                if (Kind == "Workshop") return "Workshop";
                if (Kind == "Camp") return "Camp";
                if (Kind == "GathererHut") return "Gatherer Camp";
                if (Kind == "Farm") return "Farm";
                if (Kind == "Mine") return "Mine";
                if (Kind == "FishingHut") return "Fishing Hut";
                if (Kind == "RainCatcher") return "Rain Collector";
                if (Kind == "Institution") return "Service Building";
                if (Kind == "House") return "House";
                if (Kind == "BlightPost") return "Blight Post";
                if (Kind == "Extractor") return "Geyser Pump";
                if (Kind == "Collector") return "Collector";
                return Kind;
            }
        }

        public string KindName
        {
            get { return Loc.Pick(KindZh, KindEn); }
        }
    }

    public class MapNodeInfo
    {
        public string Id { get; set; }
        public string NodeType { get; set; } // Tree, Deposit, Lake, Ore, Spring
        public string ZhName { get; set; }
        public string EnName { get; set; }

        public string DisplayName { get { return Loc.Pick(ZhName, EnName); } }
        public int SizeType { get; set; } // 0=Small, 1=Big
        public int MinGradeLevel { get; set; }
        public int Charges { get; set; }
        public string MainGood { get; set; }
        public int MainAmount { get; set; }
        public List<GoodChance> ExtraGoods { get; set; }

        public MapNodeInfo()
        {
            ExtraGoods = new List<GoodChance>();
        }
    }

    public class BiomeEffectInfo
    {
        public string Id { get; set; }
        public string ZhName { get; set; }
        public string EnName { get; set; }
        public string DescZh { get; set; }
        public string DescEn { get; set; }

        public string DisplayName { get { return Loc.Pick(ZhName, EnName); } }
        public string DisplayDesc { get { return Loc.Pick(DescZh, DescEn); } }
    }

    public class BiomeInfo
    {
        public string Id { get; set; }
        public string ZhName { get; set; }
        public string EnName { get; set; }
        public string DescZh { get; set; }
        public string DescEn { get; set; }
        public string SoilGradeZh { get; set; }
        public string SoilGradeEn { get; set; }

        public string DisplayName { get { return Loc.Pick(ZhName, EnName); } }
        public string DisplayDesc { get { return Loc.Pick(DescZh, DescEn); } }
        public string DisplaySoilGrade { get { return Loc.Pick(SoilGradeZh, SoilGradeEn); } }
        public List<string> Trees { get; set; }
        public List<string> Deposits { get; set; }
        public List<string> Ores { get; set; }
        public List<string> Springs { get; set; }
        public List<string> WantedGoods { get; set; }
        public List<BiomeEffectInfo> BiomeEffects { get; set; }

        public BiomeInfo()
        {
            Trees = new List<string>();
            Deposits = new List<string>();
            Ores = new List<string>();
            Springs = new List<string>();
            WantedGoods = new List<string>();
            BiomeEffects = new List<BiomeEffectInfo>();
        }
    }

    public class EffectInfo
    {
        public string Id { get; set; }
        public string Cls { get; set; }
        public string ZhName { get; set; }
        public string EnName { get; set; }
        public string DescZh { get; set; }
        public string DescEn { get; set; }
        public int Rarity { get; set; }

        public string DisplayName { get { return Loc.Pick(ZhName, EnName); } }
        public string DisplayDesc { get { return Loc.Pick(DescZh, DescEn); } }
        public int BuyValue { get; set; }
        public bool IsPositive { get; set; }
        public List<string> RelatedGoods { get; set; }
        public List<string> RelatedBuildings { get; set; }
        public List<string> RelatedRaces { get; set; }
        public List<string> RelatedTags { get; set; }

        public EffectInfo()
        {
            RelatedGoods = new List<string>();
            RelatedBuildings = new List<string>();
            RelatedRaces = new List<string>();
            RelatedTags = new List<string>();
        }
    }

    public class SeasonalEffectInfo
    {
        public string Id { get; set; }
        public string Kind { get; set; } // Conditional, Simple
        public string ZhName { get; set; }
        public string EnName { get; set; }
        public string DescZh { get; set; }
        public string DescEn { get; set; }

        public string DisplayName { get { return Loc.Pick(ZhName, EnName); } }
        public string DisplayDesc { get { return Loc.Pick(DescZh, DescEn); } }
        public bool IsPositive { get; set; }
        public int Season { get; set; } // 0=Drizzle, 1=Clearance, 2=Storm
        public int MinHostility { get; set; }
        public bool StacksWithHostility { get; set; }
        public bool StacksWithYear { get; set; }
        public bool ApplyWhenAllMet { get; set; }
        public List<string> RequiredNeedCategories { get; set; }
        public List<string> TargetRaces { get; set; }
        public List<string> RelatedGoods { get; set; }
        public List<string> RelatedBuildings { get; set; }

        public SeasonalEffectInfo()
        {
            RequiredNeedCategories = new List<string>();
            TargetRaces = new List<string>();
            RelatedGoods = new List<string>();
            RelatedBuildings = new List<string>();
        }
    }

    public class RelicDecisionInfo
    {
        public int Index { get; set; }
        public string LabelZh { get; set; }
        public string LabelEn { get; set; }
        public double WorkingTime { get; set; }
        public List<List<GoodAmount>> RequiredSlots { get; set; }
        public List<string> WorkingEffects { get; set; }
        public List<string> WorkingEffectsEn { get; set; }

        public string DisplayLabel { get { return Loc.Pick(LabelZh, LabelEn); } }

        public RelicDecisionInfo()
        {
            RequiredSlots = new List<List<GoodAmount>>();
            WorkingEffects = new List<string>();
            WorkingEffectsEn = new List<string>();
        }
    }

    public class RelicInfo
    {
        public string Id { get; set; }
        public string ZhName { get; set; }
        public string EnName { get; set; }
        public string DescZh { get; set; }
        public string DescEn { get; set; }
        public int DangerLevel { get; set; } // 0=Normal/Cache/Ruin, 1/2=Dangerous, 3=Forbidden
        public bool IsGladeEvent { get; set; }
        public string RuinBuildingId { get; set; }
        public List<string> ActiveEffects { get; set; }
        public List<string> ActiveEffectsEn { get; set; }
        public List<RelicDecisionInfo> Decisions { get; set; }

        public string DisplayName { get { return Loc.Pick(ZhName, EnName); } }
        public string DisplayDesc { get { return Loc.Pick(DescZh, DescEn); } }

        public RelicInfo()
        {
            ActiveEffects = new List<string>();
            ActiveEffectsEn = new List<string>();
            Decisions = new List<RelicDecisionInfo>();
        }
    }

    public class OrderInfo
    {
        public string Id { get; set; }
        public string ZhName { get; set; }
        public string EnName { get; set; }
        public string CustomDescZh { get; set; }
        public string CustomDescEn { get; set; }

        public string DisplayName { get { return Loc.Pick(ZhName, EnName); } }
        public string DisplayDesc { get { return Loc.Pick(CustomDescZh, CustomDescEn); } }
        public List<string> Tiers { get; set; }
        public List<string> ExcludedBiomes { get; set; }
        public bool CanBeFailed { get; set; }
        public double TimeToFail { get; set; }
        public List<string> RelatedGoods { get; set; }
        public List<string> RelatedBuildings { get; set; }
        public List<string> RelatedRaces { get; set; }
        public List<string> RelatedNeeds { get; set; }

        public OrderInfo()
        {
            Tiers = new List<string>();
            ExcludedBiomes = new List<string>();
            RelatedGoods = new List<string>();
            RelatedBuildings = new List<string>();
            RelatedRaces = new List<string>();
            RelatedNeeds = new List<string>();
        }
    }

    public class DiscoveredNodeSummary
    {
        public string ModelId { get; set; }
        public int Count { get; set; }
        public int TotalCharges { get; set; }
    }

    public class RaceLiveState
    {
        public string RaceId { get; set; }
        public int Population { get; set; }
        public double CurrentResolve { get; set; }
        public double TargetResolve { get; set; }
        public double LeavingProgress { get; set; }
        public double ReputationGained { get; set; }
        public double NextRepThreshold { get; set; }
        public double ProjectedStormResolve { get; set; }
        public bool IsFavored { get; set; }
        public HashSet<string> ProhibitedGoods { get; set; }

        public RaceLiveState()
        {
            ProhibitedGoods = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        public double GapToRepThreshold
        {
            get { return NextRepThreshold - TargetResolve; }
        }
    }

    public class ActiveSeasonalMystery
    {
        public string ModelId { get; set; }
        public int Season { get; set; }
        public int EffectiveMinHostility { get; set; }
        public bool IsPositive { get; set; }
        public bool IsCurrentlyActive { get; set; }
        public int Stacks { get; set; }
        public string Status { get; set; } // CurrentlyActive, WillTriggerInStorm, NearTrigger, Safe, DrizzleBuff
    }

    public class ActiveRelicState
    {
        public int Id { get; set; }
        public string ModelId { get; set; }
        public bool InvestigationStarted { get; set; }
        public bool InvestigationFinished { get; set; }
        public double WorkProgress { get; set; }
        public int DecisionIndex { get; set; }
        public List<List<string>> RewardSets { get; set; }

        public ActiveRelicState()
        {
            RewardSets = new List<List<string>>();
        }
    }

    public class ActiveOrderEntry
    {
        public int OrderId { get; set; }
        public string ModelId { get; set; }
        public string Tier { get; set; }
        public bool Picked { get; set; }
        public bool Completed { get; set; }
        public bool Failed { get; set; }
        public double TimeLeft { get; set; }
        public List<string> Rewards { get; set; }
        public List<OrderPickOption> Picks { get; set; }

        public ActiveOrderEntry()
        {
            Rewards = new List<string>();
            Picks = new List<OrderPickOption>();
        }
    }

    public class OrderPickOption
    {
        public string ModelId { get; set; }
        public List<string> Rewards { get; set; }

        public OrderPickOption()
        {
            Rewards = new List<string>();
        }
    }

    public class TraderOfferEffect
    {
        public string EffectId { get; set; }
        public bool Sold { get; set; }
        public bool Discounted { get; set; }
        public double PriceRatio { get; set; }
    }

    public class TraderVisitInfo
    {
        public string TraderName { get; set; }
        public bool IsArrived { get; set; }
        public Dictionary<string, int> GoodsStock { get; set; }
        public List<TraderOfferEffect> OfferedEffects { get; set; }

        public TraderVisitInfo()
        {
            GoodsStock = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            OfferedEffects = new List<TraderOfferEffect>();
        }
    }

    public class GameStateContext
    {
        public bool IsFromSave { get; set; }
        public bool IsSimulated { get; set; }
        public string SavePath { get; set; }
        public DateTime SyncTime { get; set; }
        public string GameVersion { get; set; }
        public string BiomeId { get; set; }
        public string Difficulty { get; set; }
        public int Year { get; set; }
        public int Season { get; set; } // 0=Drizzle, 1=Clearance, 2=Storm
        public double Reputation { get; set; }
        public double ReputationToWin { get; set; }
        public double Impatience { get; set; }
        public double ImpatienceToLose { get; set; }
        public int HostilityLevel { get; set; }
        public int HostilityPoints { get; set; }
        public string FavoriteRace { get; set; }

        public Dictionary<string, int> RacePopulation { get; set; }
        public Dictionary<string, double> RaceResolve { get; set; }
        public Dictionary<string, RaceLiveState> RaceStates { get; set; }
        public HashSet<string> UnlockedBuildings { get; set; }
        public HashSet<string> ReplacedBuildings { get; set; }
        public HashSet<string> ManualTempBuildings { get; set; }
        public Dictionary<string, int> BuiltBuildings { get; set; }
        public Dictionary<string, int> StorageGoods { get; set; }
        public HashSet<string> ActiveCornerstones { get; set; }
        public HashSet<string> ManualTempCornerstones { get; set; }

        // Weather mysteries & active stacked effects / locks
        public List<ActiveSeasonalMystery> SeasonalMysteries { get; set; }
        public Dictionary<string, int> RawGoodsProductionBonus { get; set; }
        public Dictionary<string, double> BuildingProductionBonus { get; set; }
        public Dictionary<string, double> BuildingExtraProdBonus { get; set; }
        public Dictionary<string, double> BuildingSpeedBonus { get; set; }
        public Dictionary<string, double> RecipeTagSpeedBonus { get; set; }
        public int ComfortableJobBonusResolve { get; set; }
        public double GlobalProductionRateBonus { get; set; }
        public double FuelConsumptionRate { get; set; }
        public double TraderIntervalRate { get; set; }
        public int NegativeMysteryMinHostilityShift { get; set; }
        public int GlobalThresholdBonus { get; set; }
        public Dictionary<string, int> RaceThresholdBonus { get; set; }
        public bool IsTradeBlocked { get; set; }
        public bool IsTradeSlowed { get; set; }
        public bool IsResolveReputationLocked { get; set; }
        public bool IsFavoringLocked { get; set; }
        public bool IsConsumptionControlLocked { get; set; }
        public bool IsHearthSacrificeLocked { get; set; }
        public bool IsOrdersBlocked { get; set; }
        public bool IsSpringsBlocked { get; set; }
        public bool IsPauseBlocked { get; set; }
        public bool IsGladeInfoBlocked { get; set; }
        public bool IsNoGladeHostility { get; set; }
        public double GrassAmountRatio { get; set; }
        public List<string> MapModifierIds { get; set; }
        public HashSet<string> ManualTempOrders { get; set; }

        // Survival & Crisis Metrics
        public double EstimatedFuelMinutes { get; set; }
        public int TotalFoodUnits { get; set; }
        public double FoodPerCapita { get; set; }
        public bool IsBlightActive { get; set; }
        public int TotalActiveCysts { get; set; }
        public int BuiltHearthsCount { get; set; }
        public int BuiltBlightPosts { get; set; }
        public int PurgingFireStock { get; set; }
        public HashSet<string> AllowedFuels { get; set; }

        // Active Glade Events / Caches / Ruins
        public List<ActiveRelicState> ActiveRelics { get; set; }
        public HashSet<string> DiscoveredRuinedBuildings { get; set; }

        // Fog-of-war safe discovered world resources
        public int DiscoveredFertileSoilCount { get; set; }
        public int BuiltFarmfieldsCount { get; set; }
        public Dictionary<string, DiscoveredNodeSummary> DiscoveredDeposits { get; set; }
        public Dictionary<string, DiscoveredNodeSummary> DiscoveredLakes { get; set; }
        public Dictionary<string, DiscoveredNodeSummary> DiscoveredOres { get; set; }
        public Dictionary<string, DiscoveredNodeSummary> DiscoveredSprings { get; set; }
        public Dictionary<string, int> TreeCounts { get; set; }
        public int TotalGlades { get; set; }
        public int DiscoveredGlades { get; set; }

        // Pending decision choices captured from Save.save
        public List<string> PendingBlueprintOptions { get; set; }
        public List<string> PendingCornerstoneOptions { get; set; }
        public List<ActiveOrderEntry> Orders { get; set; }
        public TraderVisitInfo VisitingTrader { get; set; }

        public GameStateContext()
        {
            Year = 1;
            BiomeId = "Royal Woodlands";
            ReputationToWin = 14;
            ImpatienceToLose = 14;
            FuelConsumptionRate = 1.0;
            TraderIntervalRate = 1.0;
            ComfortableJobBonusResolve = 5;
            BuiltHearthsCount = 1;
            EstimatedFuelMinutes = 99.0;
            FoodPerCapita = 10.0;
            GrassAmountRatio = 1.0;

            RacePopulation = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            RaceResolve = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            RaceStates = new Dictionary<string, RaceLiveState>(StringComparer.OrdinalIgnoreCase);
            UnlockedBuildings = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            ReplacedBuildings = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            ManualTempBuildings = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            BuiltBuildings = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            StorageGoods = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            ActiveCornerstones = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            ManualTempCornerstones = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            ManualTempOrders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            MapModifierIds = new List<string>();

            SeasonalMysteries = new List<ActiveSeasonalMystery>();
            RawGoodsProductionBonus = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            BuildingProductionBonus = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            BuildingExtraProdBonus = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            BuildingSpeedBonus = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            RecipeTagSpeedBonus = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            RaceThresholdBonus = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            AllowedFuels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            ActiveRelics = new List<ActiveRelicState>();
            DiscoveredRuinedBuildings = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            DiscoveredDeposits = new Dictionary<string, DiscoveredNodeSummary>(StringComparer.OrdinalIgnoreCase);
            DiscoveredLakes = new Dictionary<string, DiscoveredNodeSummary>(StringComparer.OrdinalIgnoreCase);
            DiscoveredOres = new Dictionary<string, DiscoveredNodeSummary>(StringComparer.OrdinalIgnoreCase);
            DiscoveredSprings = new Dictionary<string, DiscoveredNodeSummary>(StringComparer.OrdinalIgnoreCase);
            TreeCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            PendingBlueprintOptions = new List<string>();
            PendingCornerstoneOptions = new List<string>();
            Orders = new List<ActiveOrderEntry>();
        }

        public string SeasonZh
        {
            get
            {
                if (Season == 0) return "细雨";
                if (Season == 1) return "晴朗";
                if (Season == 2) return "风暴";
                return "未知";
            }
        }

        public string SeasonEn
        {
            get
            {
                if (Season == 0) return "Drizzle";
                if (Season == 1) return "Clearance";
                if (Season == 2) return "Storm";
                return "Unknown";
            }
        }

        public string SeasonName
        {
            get { return Loc.Pick(SeasonZh, SeasonEn); }
        }

        public int TotalPopulation
        {
            get
            {
                int sum = 0;
                foreach (var kv in RacePopulation) sum += kv.Value;
                return sum;
            }
        }

        public HashSet<string> EffectiveUnlockedBuildings()
        {
            var set = new HashSet<string>(UnlockedBuildings, StringComparer.OrdinalIgnoreCase);
            foreach (var b in ManualTempBuildings) set.Add(b);
            foreach (var kv in BuiltBuildings)
            {
                if (kv.Value > 0) set.Add(kv.Key);
            }
            return set;
        }

        public HashSet<string> EffectiveCornerstones()
        {
            var set = new HashSet<string>(ActiveCornerstones, StringComparer.OrdinalIgnoreCase);
            foreach (var c in ManualTempCornerstones) set.Add(c);
            return set;
        }

        public HashSet<string> EffectiveActiveOrderIds()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var ord in Orders)
            {
                if (ord.Picked && !ord.Completed && !ord.Failed && !string.IsNullOrEmpty(ord.ModelId))
                    set.Add(ord.ModelId);
            }
            foreach (var oid in ManualTempOrders)
            {
                if (!string.IsNullOrEmpty(oid)) set.Add(oid);
            }
            return set;
        }

        public int GetStorage(string goodId)
        {
            if (string.IsNullOrEmpty(goodId)) return 0;
            int v;
            return StorageGoods.TryGetValue(goodId, out v) ? v : 0;
        }

        public GameStateContext Clone()
        {
            var c = new GameStateContext();
            c.IsFromSave = this.IsFromSave;
            c.IsSimulated = this.IsSimulated;
            c.SavePath = this.SavePath;
            c.SyncTime = this.SyncTime;
            c.GameVersion = this.GameVersion;
            c.BiomeId = this.BiomeId;
            c.Difficulty = this.Difficulty;
            c.Year = this.Year;
            c.Season = this.Season;
            c.Reputation = this.Reputation;
            c.ReputationToWin = this.ReputationToWin;
            c.Impatience = this.Impatience;
            c.ImpatienceToLose = this.ImpatienceToLose;
            c.HostilityLevel = this.HostilityLevel;
            c.HostilityPoints = this.HostilityPoints;
            c.FavoriteRace = this.FavoriteRace;
            foreach (var kv in this.RacePopulation) c.RacePopulation[kv.Key] = kv.Value;
            foreach (var kv in this.RaceResolve) c.RaceResolve[kv.Key] = kv.Value;
            foreach (var kv in this.RaceStates)
            {
                var src = kv.Value;
                var dst = new RaceLiveState
                {
                    RaceId = src.RaceId, Population = src.Population,
                    CurrentResolve = src.CurrentResolve, TargetResolve = src.TargetResolve,
                    LeavingProgress = src.LeavingProgress, ReputationGained = src.ReputationGained,
                    NextRepThreshold = src.NextRepThreshold, ProjectedStormResolve = src.ProjectedStormResolve,
                    IsFavored = src.IsFavored
                };
                foreach (var pg in src.ProhibitedGoods) dst.ProhibitedGoods.Add(pg);
                c.RaceStates[kv.Key] = dst;
            }
            foreach (var x in this.UnlockedBuildings) c.UnlockedBuildings.Add(x);
            foreach (var x in this.ReplacedBuildings) c.ReplacedBuildings.Add(x);
            foreach (var x in this.ManualTempBuildings) c.ManualTempBuildings.Add(x);
            foreach (var kv in this.BuiltBuildings) c.BuiltBuildings[kv.Key] = kv.Value;
            foreach (var kv in this.StorageGoods) c.StorageGoods[kv.Key] = kv.Value;
            foreach (var x in this.ActiveCornerstones) c.ActiveCornerstones.Add(x);
            foreach (var x in this.ManualTempCornerstones) c.ManualTempCornerstones.Add(x);
            foreach (var x in this.ManualTempOrders) c.ManualTempOrders.Add(x);
            c.MapModifierIds.AddRange(this.MapModifierIds);
            c.SeasonalMysteries.AddRange(this.SeasonalMysteries);
            foreach (var kv in this.RawGoodsProductionBonus) c.RawGoodsProductionBonus[kv.Key] = kv.Value;
            foreach (var kv in this.BuildingProductionBonus) c.BuildingProductionBonus[kv.Key] = kv.Value;
            foreach (var kv in this.BuildingExtraProdBonus) c.BuildingExtraProdBonus[kv.Key] = kv.Value;
            foreach (var kv in this.BuildingSpeedBonus) c.BuildingSpeedBonus[kv.Key] = kv.Value;
            foreach (var kv in this.RecipeTagSpeedBonus) c.RecipeTagSpeedBonus[kv.Key] = kv.Value;
            c.ComfortableJobBonusResolve = this.ComfortableJobBonusResolve;
            c.GlobalProductionRateBonus = this.GlobalProductionRateBonus;
            c.FuelConsumptionRate = this.FuelConsumptionRate;
            c.TraderIntervalRate = this.TraderIntervalRate;
            c.NegativeMysteryMinHostilityShift = this.NegativeMysteryMinHostilityShift;
            c.GlobalThresholdBonus = this.GlobalThresholdBonus;
            foreach (var kv in this.RaceThresholdBonus) c.RaceThresholdBonus[kv.Key] = kv.Value;
            c.IsTradeBlocked = this.IsTradeBlocked;
            c.IsTradeSlowed = this.IsTradeSlowed;
            c.IsResolveReputationLocked = this.IsResolveReputationLocked;
            c.IsFavoringLocked = this.IsFavoringLocked;
            c.IsConsumptionControlLocked = this.IsConsumptionControlLocked;
            c.IsHearthSacrificeLocked = this.IsHearthSacrificeLocked;
            c.IsOrdersBlocked = this.IsOrdersBlocked;
            c.IsSpringsBlocked = this.IsSpringsBlocked;
            c.IsPauseBlocked = this.IsPauseBlocked;
            c.IsGladeInfoBlocked = this.IsGladeInfoBlocked;
            c.IsNoGladeHostility = this.IsNoGladeHostility;
            c.GrassAmountRatio = this.GrassAmountRatio;
            c.EstimatedFuelMinutes = this.EstimatedFuelMinutes;
            c.TotalFoodUnits = this.TotalFoodUnits;
            c.FoodPerCapita = this.FoodPerCapita;
            c.IsBlightActive = this.IsBlightActive;
            c.TotalActiveCysts = this.TotalActiveCysts;
            c.BuiltHearthsCount = this.BuiltHearthsCount;
            c.BuiltBlightPosts = this.BuiltBlightPosts;
            c.PurgingFireStock = this.PurgingFireStock;
            foreach (var af in this.AllowedFuels) c.AllowedFuels.Add(af);
            c.ActiveRelics.AddRange(this.ActiveRelics);
            foreach (var rb in this.DiscoveredRuinedBuildings) c.DiscoveredRuinedBuildings.Add(rb);
            c.DiscoveredFertileSoilCount = this.DiscoveredFertileSoilCount;
            c.BuiltFarmfieldsCount = this.BuiltFarmfieldsCount;
            foreach (var kv in this.DiscoveredDeposits) c.DiscoveredDeposits[kv.Key] = new DiscoveredNodeSummary { ModelId = kv.Value.ModelId, Count = kv.Value.Count, TotalCharges = kv.Value.TotalCharges };
            foreach (var kv in this.DiscoveredLakes) c.DiscoveredLakes[kv.Key] = new DiscoveredNodeSummary { ModelId = kv.Value.ModelId, Count = kv.Value.Count, TotalCharges = kv.Value.TotalCharges };
            foreach (var kv in this.DiscoveredOres) c.DiscoveredOres[kv.Key] = new DiscoveredNodeSummary { ModelId = kv.Value.ModelId, Count = kv.Value.Count, TotalCharges = kv.Value.TotalCharges };
            foreach (var kv in this.DiscoveredSprings) c.DiscoveredSprings[kv.Key] = new DiscoveredNodeSummary { ModelId = kv.Value.ModelId, Count = kv.Value.Count, TotalCharges = kv.Value.TotalCharges };
            foreach (var kv in this.TreeCounts) c.TreeCounts[kv.Key] = kv.Value;
            c.TotalGlades = this.TotalGlades;
            c.DiscoveredGlades = this.DiscoveredGlades;
            c.PendingBlueprintOptions.AddRange(this.PendingBlueprintOptions);
            c.PendingCornerstoneOptions.AddRange(this.PendingCornerstoneOptions);
            c.Orders.AddRange(this.Orders);
            c.VisitingTrader = this.VisitingTrader;
            return c;
        }
    }

    public class DimensionScore
    {
        public string Name { get; set; }
        public double Score { get; set; }
        public double MaxScore { get; set; }
        public string ColorHex { get; set; }
    }

    public class RecipeDiagLine
    {
        public string RecipeId { get; set; }
        public string OutputGoodId { get; set; }
        public string OutputGoodZh { get; set; }
        public int Stars { get; set; }
        public int OutputAmount { get; set; }
        public double ProductionTime { get; set; }
        public double Readiness { get; set; }
        public bool IsBroken { get; set; }
        public string StatusText { get; set; }
        public List<string> SlotDetails { get; set; }
        public List<string> MissingSlotGoods { get; set; }

        public RecipeDiagLine()
        {
            SlotDetails = new List<string>();
            MissingSlotGoods = new List<string>();
        }
    }

    public class EvaluationResult
    {
        public string ItemType { get; set; } // Building, Effect, Order
        public string ItemId { get; set; }
        public string Title { get; set; }
        public string Subtitle { get; set; }
        public int TotalScore { get; set; }
        public string Tier { get; set; } // S, A, B, C, D
        public string TierColorHex { get; set; }
        public bool IsBrokenChain { get; set; }
        public bool IsRescueLink { get; set; }
        public List<DimensionScore> Dimensions { get; set; }
        public List<string> Pros { get; set; }
        public List<string> Warnings { get; set; }
        public List<RecipeDiagLine> RecipeDiags { get; set; }
        public string TagSummary { get; set; }

        public EvaluationResult()
        {
            Dimensions = new List<DimensionScore>();
            Pros = new List<string>();
            Warnings = new List<string>();
            RecipeDiags = new List<RecipeDiagLine>();
        }
    }
}
