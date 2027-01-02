using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace AtsHelper
{
    public class GameDatabase
    {
        public string GameVersion { get; private set; }
        public List<GoodInfo> Goods { get; private set; }
        public List<RaceInfo> Races { get; private set; }
        public List<NeedInfo> Needs { get; private set; }
        public List<BuildingTagInfo> BuildingTags { get; private set; }
        public List<BuildingInfo> Buildings { get; private set; }
        public List<BiomeInfo> Biomes { get; private set; }
        public List<EffectInfo> Effects { get; private set; }
        public List<OrderInfo> Orders { get; private set; }
        public List<SeasonalEffectInfo> SeasonalEffects { get; private set; }
        public List<RelicInfo> Relics { get; private set; }

        public Dictionary<string, GoodInfo> GoodsById { get; private set; }
        public Dictionary<string, GoodInfo> GoodsByShortId { get; private set; }
        public Dictionary<string, RaceInfo> RacesById { get; private set; }
        public Dictionary<string, NeedInfo> NeedsById { get; private set; }
        public Dictionary<string, BuildingTagInfo> TagsById { get; private set; }
        public Dictionary<string, BuildingInfo> BuildingsById { get; private set; }
        public Dictionary<string, BiomeInfo> BiomesById { get; private set; }
        public Dictionary<string, EffectInfo> EffectsById { get; private set; }
        public Dictionary<string, OrderInfo> OrdersById { get; private set; }
        public Dictionary<string, SeasonalEffectInfo> SeasonalEffectsById { get; private set; }
        public Dictionary<string, RelicInfo> RelicsById { get; private set; }

        public Dictionary<string, MapNodeInfo> TreesById { get; private set; }
        public Dictionary<string, MapNodeInfo> DepositsById { get; private set; }
        public Dictionary<string, MapNodeInfo> LakesById { get; private set; }
        public Dictionary<string, MapNodeInfo> OresById { get; private set; }
        public Dictionary<string, MapNodeInfo> SpringsById { get; private set; }

        // Forward & Reverse supply-chain indexes
        // goodId -> all buildings & recipes that produce it (workshop/gather/farm/mine/fish/rain)
        public Dictionary<string, List<ProducerRef>> ProducersByGood { get; private set; }
        // goodId -> all workshop recipes & institution recipes that consume it
        public Dictionary<string, List<ConsumerRef>> ConsumersByGood { get; private set; }
        // goodId -> all races whose Need consumes this good
        public Dictionary<string, List<RaceNeedRef>> RaceNeedsByGood { get; private set; }
        // goodId -> map deposits/lakes/ores/trees/springs that yield this good (main or extra)
        public Dictionary<string, List<MapNodeSourceRef>> NodeSourcesByGood { get; private set; }

        public class ProducerRef
        {
            public BuildingInfo Building { get; set; }
            public RecipeInfo Recipe { get; set; }
            public bool IsGather { get; set; }
        }

        public class ConsumerRef
        {
            public BuildingInfo Building { get; set; }
            public RecipeInfo Recipe { get; set; }
            public ServedNeedInfo ServedNeed { get; set; }
            public bool IsInstitution { get; set; }
        }

        public class RaceNeedRef
        {
            public RaceInfo Race { get; set; }
            public NeedInfo Need { get; set; }
        }

        public class MapNodeSourceRef
        {
            public MapNodeInfo Node { get; set; }
            public bool IsExtra { get; set; }
            public double Chance { get; set; }
        }

        public GameDatabase()
        {
            Goods = new List<GoodInfo>();
            Races = new List<RaceInfo>();
            Needs = new List<NeedInfo>();
            BuildingTags = new List<BuildingTagInfo>();
            Buildings = new List<BuildingInfo>();
            Biomes = new List<BiomeInfo>();
            Effects = new List<EffectInfo>();
            Orders = new List<OrderInfo>();
            SeasonalEffects = new List<SeasonalEffectInfo>();
            Relics = new List<RelicInfo>();

            GoodsById = new Dictionary<string, GoodInfo>(StringComparer.OrdinalIgnoreCase);
            GoodsByShortId = new Dictionary<string, GoodInfo>(StringComparer.OrdinalIgnoreCase);
            RacesById = new Dictionary<string, RaceInfo>(StringComparer.OrdinalIgnoreCase);
            NeedsById = new Dictionary<string, NeedInfo>(StringComparer.OrdinalIgnoreCase);
            TagsById = new Dictionary<string, BuildingTagInfo>(StringComparer.OrdinalIgnoreCase);
            BuildingsById = new Dictionary<string, BuildingInfo>(StringComparer.OrdinalIgnoreCase);
            BiomesById = new Dictionary<string, BiomeInfo>(StringComparer.OrdinalIgnoreCase);
            EffectsById = new Dictionary<string, EffectInfo>(StringComparer.OrdinalIgnoreCase);
            OrdersById = new Dictionary<string, OrderInfo>(StringComparer.OrdinalIgnoreCase);
            SeasonalEffectsById = new Dictionary<string, SeasonalEffectInfo>(StringComparer.OrdinalIgnoreCase);
            RelicsById = new Dictionary<string, RelicInfo>(StringComparer.OrdinalIgnoreCase);

            TreesById = new Dictionary<string, MapNodeInfo>(StringComparer.OrdinalIgnoreCase);
            DepositsById = new Dictionary<string, MapNodeInfo>(StringComparer.OrdinalIgnoreCase);
            LakesById = new Dictionary<string, MapNodeInfo>(StringComparer.OrdinalIgnoreCase);
            OresById = new Dictionary<string, MapNodeInfo>(StringComparer.OrdinalIgnoreCase);
            SpringsById = new Dictionary<string, MapNodeInfo>(StringComparer.OrdinalIgnoreCase);

            ProducersByGood = new Dictionary<string, List<ProducerRef>>(StringComparer.OrdinalIgnoreCase);
            ConsumersByGood = new Dictionary<string, List<ConsumerRef>>(StringComparer.OrdinalIgnoreCase);
            RaceNeedsByGood = new Dictionary<string, List<RaceNeedRef>>(StringComparer.OrdinalIgnoreCase);
            NodeSourcesByGood = new Dictionary<string, List<MapNodeSourceRef>>(StringComparer.OrdinalIgnoreCase);
        }

        public static GameDatabase LoadFromFile(string jsonPath)
        {
            string raw = File.ReadAllText(jsonPath, Encoding.UTF8);
            var ser = new JavaScriptSerializer();
            ser.MaxJsonLength = int.MaxValue;
            ser.RecursionLimit = 100;
            var root = ser.Deserialize<Dictionary<string, object>>(raw);

            var db = new GameDatabase();
            db.GameVersion = GetStr(root, "gameVersion");

            // Goods
            foreach (var d in GetDictList(root, "goods"))
            {
                var g = new GoodInfo();
                g.Id = GetStr(d, "id");
                g.ShortId = GetStr(d, "shortId");
                g.ZhName = GetStr(d, "zhName");
                g.EnName = GetStr(d, "enName");
                g.Category = GetStr(d, "category");
                g.CategoryZh = GetStr(d, "categoryZh");
                g.CategoryEn = GetStr(d, "categoryEn");
                g.Eatable = GetBool(d, "eatable");
                g.EatingFullness = GetDouble(d, "eatingFullness");
                g.CanBeBurned = GetBool(d, "canBeBurned");
                g.BurningTime = GetDouble(d, "burningTime");
                g.SellValue = GetDouble(d, "sellValue");
                g.BuyValue = GetDouble(d, "buyValue");
                g.Order = GetInt(d, "order");
                g.Tags = GetStrList(d, "tags");
                g.DescZh = GetStr(d, "descZh");
                g.DescEn = GetStr(d, "descEn");
                db.Goods.Add(g);
                db.GoodsById[g.Id] = g;
                if (!string.IsNullOrEmpty(g.ShortId) && !db.GoodsByShortId.ContainsKey(g.ShortId))
                    db.GoodsByShortId[g.ShortId] = g;
            }

            // Needs
            foreach (var d in GetDictList(root, "needs"))
            {
                var n = ParseNeed(d);
                db.Needs.Add(n);
                db.NeedsById[n.Id] = n;
            }

            // BuildingTags
            foreach (var d in GetDictList(root, "buildingTags"))
            {
                var t = new BuildingTagInfo();
                t.Id = GetStr(d, "id");
                t.ZhName = GetStr(d, "zhName");
                t.EnName = GetStr(d, "enName");
                t.Tooltip = GetStr(d, "tooltip");
                t.TooltipEn = GetStr(d, "tooltipEn");
                t.Visible = GetBool(d, "visible");
                db.BuildingTags.Add(t);
                db.TagsById[t.Id] = t;
            }

            // Races
            foreach (var d in GetDictList(root, "races"))
            {
                var r = new RaceInfo();
                r.Id = GetStr(d, "id");
                r.ZhName = GetStr(d, "zhName");
                r.EnName = GetStr(d, "enName");
                r.ShortDescZh = GetStr(d, "shortDescZh");
                r.ShortDescEn = GetStr(d, "shortDescEn");
                r.PassiveDescZh = GetStr(d, "passiveDescZh");
                r.PassiveDescEn = GetStr(d, "passiveDescEn");
                r.ResilienceZh = GetStr(d, "resilienceZh");
                r.ResilienceEn = GetStr(d, "resilienceEn");
                r.RevealDescZh = GetStr(d, "revealDescZh");
                r.RevealDescEn = GetStr(d, "revealDescEn");
                r.FirekeeperZh = GetStr(d, "firekeeperZh");
                r.FirekeeperEn = GetStr(d, "firekeeperEn");
                r.InitialResolve = GetDouble(d, "initialResolve");
                r.ResolveThresholdStart = GetDouble(d, "resolveThresholdStart");
                r.ResolveThresholdMax = GetDouble(d, "resolveThresholdMax");
                if (r.ResolveThresholdMax <= 0) r.ResolveThresholdMax = 50.0;
                r.ThresholdIncrease = GetDouble(d, "thresholdIncrease");
                r.NeedsInterval = GetDouble(d, "needsInterval");
                r.HungerTolerance = GetInt(d, "hungerTolerance");
                r.Order = GetInt(d, "order");
                foreach (var nd in GetDictList(d, "needs")) r.Needs.Add(ParseNeed(nd));
                foreach (var cd in GetDictList(d, "characteristics"))
                {
                    r.Characteristics.Add(new RaceCharInfo
                    {
                        TagId = GetStr(cd, "tagId"),
                        TagZh = GetStr(cd, "tagZh"),
                        TagEn = GetStr(cd, "tagEn"),
                        BonusType = GetStr(cd, "bonusType"),
                        BonusDesc = GetStr(cd, "bonusDesc"),
                        BonusDescEn = GetStr(cd, "bonusDescEn")
                    });
                }
                r.RacialBuildings = GetStrList(d, "racialBuildings");
                db.Races.Add(r);
                db.RacesById[r.Id] = r;
            }

            // Buildings
            foreach (var d in GetDictList(root, "buildings"))
            {
                var b = new BuildingInfo();
                b.Id = GetStr(d, "id");
                b.Kind = GetStr(d, "kind");
                b.ZhName = GetStr(d, "zhName");
                b.EnName = GetStr(d, "enName");
                b.CategoryZh = GetStr(d, "categoryZh");
                b.CategoryEn = GetStr(d, "categoryEn");
                b.DescZh = GetStr(d, "descZh");
                b.DescEn = GetStr(d, "descEn");
                b.IsActive = GetBool(d, "isActive");
                b.CanBePicked = GetBool(d, "canBePicked");
                b.InitiallyEssential = GetBool(d, "initiallyEssential");
                b.Replaces = GetStr(d, "replaces");
                b.ConstructionCosts = ParseGoodAmounts(d, "constructionCosts");
                b.Tags = GetStrList(d, "tags");
                b.WorkplacesCount = GetInt(d, "workplacesCount");
                b.RainpunkWater = GetStr(d, "rainpunkWater");
                b.RequiresFertileSoil = GetBool(d, "requiresFertileSoil");
                b.RequiresSpring = GetBool(d, "requiresSpring");
                b.HousingPlaces = GetInt(d, "housingPlaces");
                b.HousingRaces = GetStrList(d, "housingRaces");
                b.ActiveEffectsIds = GetStrList(d, "activeEffectsIds");

                foreach (var rd in GetDictList(d, "recipes")) b.Recipes.Add(ParseRecipe(rd));
                foreach (var rd in GetDictList(d, "gatherRecipes")) b.GatherRecipes.Add(ParseRecipe(rd));
                foreach (var sd in GetDictList(d, "servedNeeds"))
                {
                    b.ServedNeeds.Add(new ServedNeedInfo
                    {
                        Id = GetStr(sd, "id"),
                        NeedId = GetStr(sd, "needId"),
                        NeedZh = GetStr(sd, "needZh"),
                        NeedEn = GetStr(sd, "needEn"),
                        IsGoodConsumed = GetBool(sd, "isGoodConsumed"),
                        RequiredGoods = ParseGoodAmounts(sd, "requiredGoods")
                    });
                }

                db.Buildings.Add(b);
                db.BuildingsById[b.Id] = b;
            }

            // Map Nodes
            var mn = GetDict(root, "mapNodes");
            if (mn != null)
            {
                LoadNodes(mn, "trees", "Tree", db.TreesById);
                LoadNodes(mn, "deposits", "Deposit", db.DepositsById);
                LoadNodes(mn, "lakes", "Lake", db.LakesById);
                LoadNodes(mn, "ores", "Ore", db.OresById);
                LoadNodes(mn, "springs", "Spring", db.SpringsById);
            }

            // Biomes
            foreach (var d in GetDictList(root, "biomes"))
            {
                var bm = new BiomeInfo();
                bm.Id = GetStr(d, "id");
                bm.ZhName = GetStr(d, "zhName");
                bm.EnName = GetStr(d, "enName");
                bm.DescZh = GetStr(d, "descZh");
                bm.DescEn = GetStr(d, "descEn");
                bm.SoilGradeZh = GetStr(d, "soilGradeZh");
                bm.SoilGradeEn = GetStr(d, "soilGradeEn");
                bm.Trees = GetStrList(d, "trees");
                bm.Deposits = GetStrList(d, "deposits");
                bm.Ores = GetStrList(d, "ores");
                bm.Springs = GetStrList(d, "springs");
                bm.WantedGoods = GetStrList(d, "wantedGoods");
                foreach (var bed in GetDictList(d, "biomeEffects"))
                {
                    bm.BiomeEffects.Add(new BiomeEffectInfo
                    {
                        Id = GetStr(bed, "id"),
                        ZhName = GetStr(bed, "zhName"),
                        EnName = GetStr(bed, "enName"),
                        DescZh = GetStr(bed, "descZh"),
                        DescEn = GetStr(bed, "descEn")
                    });
                }
                db.Biomes.Add(bm);
                db.BiomesById[bm.Id] = bm;
            }

            // Effects
            foreach (var d in GetDictList(root, "effects"))
            {
                var e = new EffectInfo();
                e.Id = GetStr(d, "id");
                e.Cls = GetStr(d, "cls");
                e.ZhName = GetStr(d, "zhName");
                e.EnName = GetStr(d, "enName");
                e.DescZh = GetStr(d, "descZh");
                e.DescEn = GetStr(d, "descEn");
                e.Rarity = GetInt(d, "rarity");
                e.BuyValue = GetInt(d, "buyValue");
                e.IsPositive = GetBool(d, "isPositive");
                e.RelatedGoods = GetStrList(d, "relatedGoods");
                e.RelatedBuildings = GetStrList(d, "relatedBuildings");
                e.RelatedRaces = GetStrList(d, "relatedRaces");
                e.RelatedTags = GetStrList(d, "relatedTags");
                db.Effects.Add(e);
                db.EffectsById[e.Id] = e;
            }

            // Orders
            foreach (var d in GetDictList(root, "orders"))
            {
                var o = new OrderInfo();
                o.Id = GetStr(d, "id");
                o.ZhName = GetStr(d, "zhName");
                o.EnName = GetStr(d, "enName");
                o.CustomDescZh = GetStr(d, "customDescZh");
                o.CustomDescEn = GetStr(d, "customDescEn");
                o.Tiers = GetStrList(d, "tiers");
                o.ExcludedBiomes = GetStrList(d, "excludedBiomes");
                o.CanBeFailed = GetBool(d, "canBeFailed");
                o.TimeToFail = GetDouble(d, "timeToFail");
                o.RelatedGoods = GetStrList(d, "relatedGoods");
                o.RelatedBuildings = GetStrList(d, "relatedBuildings");
                o.RelatedRaces = GetStrList(d, "relatedRaces");
                o.RelatedNeeds = GetStrList(d, "relatedNeeds");
                db.Orders.Add(o);
                db.OrdersById[o.Id] = o;
            }

            // Seasonal Effects (Weather Mysteries)
            foreach (var d in GetDictList(root, "seasonalEffects"))
            {
                var se = new SeasonalEffectInfo
                {
                    Id = GetStr(d, "id"),
                    Kind = GetStr(d, "kind"),
                    ZhName = GetStr(d, "zhName"),
                    EnName = GetStr(d, "enName"),
                    DescZh = GetStr(d, "descZh"),
                    DescEn = GetStr(d, "descEn"),
                    IsPositive = GetBool(d, "isPositive"),
                    Season = GetInt(d, "season"),
                    MinHostility = GetInt(d, "minHostility"),
                    StacksWithHostility = GetBool(d, "stacksWithHostility"),
                    StacksWithYear = GetBool(d, "stacksWithYear"),
                    ApplyWhenAllMet = GetBool(d, "applyWhenAllMet"),
                    RequiredNeedCategories = GetStrList(d, "requiredNeedCategories"),
                    TargetRaces = GetStrList(d, "targetRaces"),
                    RelatedGoods = GetStrList(d, "relatedGoods"),
                    RelatedBuildings = GetStrList(d, "relatedBuildings")
                };
                db.SeasonalEffects.Add(se);
                db.SeasonalEffectsById[se.Id] = se;
            }

            // Relics (Glade Events / Caches / Ruins)
            foreach (var d in GetDictList(root, "relics"))
            {
                var rl = new RelicInfo
                {
                    Id = GetStr(d, "id"),
                    ZhName = GetStr(d, "zhName"),
                    EnName = GetStr(d, "enName"),
                    DescZh = GetStr(d, "descZh"),
                    DescEn = GetStr(d, "descEn"),
                    DangerLevel = GetInt(d, "dangerLevel"),
                    IsGladeEvent = GetBool(d, "isGladeEvent"),
                    RuinBuildingId = GetStr(d, "ruinBuildingId"),
                    ActiveEffects = GetStrList(d, "activeEffects"),
                    ActiveEffectsEn = GetStrList(d, "activeEffectsEn")
                };
                foreach (var dd in GetDictList(d, "decisions"))
                {
                    var dec = new RelicDecisionInfo
                    {
                        Index = GetInt(dd, "index"),
                        LabelZh = GetStr(dd, "labelZh"),
                        LabelEn = GetStr(dd, "labelEn"),
                        WorkingTime = GetDouble(dd, "workingTime"),
                        WorkingEffects = GetStrList(dd, "workingEffects"),
                        WorkingEffectsEn = GetStrList(dd, "workingEffectsEn")
                    };
                    object rsObj;
                    if (dd.TryGetValue("requiredSlots", out rsObj) && rsObj is ArrayList)
                    {
                        foreach (var sItem in (ArrayList)rsObj)
                        {
                            if (sItem is ArrayList)
                            {
                                var slot = new List<GoodAmount>();
                                foreach (var gItem in (ArrayList)sItem)
                                {
                                    var gd = gItem as Dictionary<string, object>;
                                    if (gd != null)
                                        slot.Add(new GoodAmount { GoodId = GetStr(gd, "goodId"), Amount = GetInt(gd, "amount") });
                                }
                                if (slot.Count > 0) dec.RequiredSlots.Add(slot);
                            }
                        }
                    }
                    rl.Decisions.Add(dec);
                }
                db.Relics.Add(rl);
                db.RelicsById[rl.Id] = rl;
            }

            db.BuildIndexes();
            return db;
        }

        private void BuildIndexes()
        {
            foreach (var b in Buildings)
            {
                foreach (var r in b.Recipes)
                {
                    if (!string.IsNullOrEmpty(r.OutputGoodId))
                        AddProducer(r.OutputGoodId, b, r, false);
                    foreach (var slot in r.InputSlots)
                    {
                        var seenInSlot = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var ga in slot)
                        {
                            if (!string.IsNullOrEmpty(ga.GoodId) && seenInSlot.Add(ga.GoodId))
                                AddConsumer(ga.GoodId, b, r, null, false);
                        }
                    }
                }
                foreach (var r in b.GatherRecipes)
                {
                    if (!string.IsNullOrEmpty(r.OutputGoodId))
                        AddProducer(r.OutputGoodId, b, r, true);
                    foreach (var ex in r.ExtraGoods)
                    {
                        if (!string.IsNullOrEmpty(ex.GoodId))
                            AddProducer(ex.GoodId, b, r, true);
                    }
                }
                if (b.Kind == "Institution")
                {
                    foreach (var sn in b.ServedNeeds)
                    {
                        foreach (var rg in sn.RequiredGoods)
                        {
                            AddConsumer(rg.GoodId, b, null, sn, true);
                        }
                    }
                }
            }

            // Sort producers by stars desc, non-fallback first
            foreach (var kv in ProducersByGood)
            {
                kv.Value.Sort((a, b) =>
                {
                    int fa = a.Building.IsFallbackStarter() ? 1 : 0;
                    int fb = b.Building.IsFallbackStarter() ? 1 : 0;
                    if (fa != fb) return fa - fb;
                    int sa = a.Recipe != null ? a.Recipe.Stars : 0;
                    int sb = b.Recipe != null ? b.Recipe.Stars : 0;
                    if (sa != sb) return sb - sa;
                    return string.Compare(a.Building.ZhName, b.Building.ZhName, StringComparison.Ordinal);
                });
            }

            foreach (var race in Races)
            {
                foreach (var need in race.Needs)
                {
                    if (string.IsNullOrEmpty(need.GoodId)) continue;
                    List<RaceNeedRef> list;
                    if (!RaceNeedsByGood.TryGetValue(need.GoodId, out list))
                    {
                        list = new List<RaceNeedRef>();
                        RaceNeedsByGood[need.GoodId] = list;
                    }
                    list.Add(new RaceNeedRef { Race = race, Need = need });
                }
            }

            IndexNodes(TreesById.Values);
            IndexNodes(DepositsById.Values);
            IndexNodes(LakesById.Values);
            IndexNodes(OresById.Values);
            IndexNodes(SpringsById.Values);
        }

        private void IndexNodes(IEnumerable<MapNodeInfo> nodes)
        {
            foreach (var n in nodes)
            {
                if (!string.IsNullOrEmpty(n.MainGood))
                    AddNodeSource(n.MainGood, n, false, 1.0);
                foreach (var ex in n.ExtraGoods)
                {
                    if (!string.IsNullOrEmpty(ex.GoodId))
                        AddNodeSource(ex.GoodId, n, true, ex.Chance);
                }
            }
        }

        private void AddProducer(string goodId, BuildingInfo b, RecipeInfo r, bool isGather)
        {
            List<ProducerRef> list;
            if (!ProducersByGood.TryGetValue(goodId, out list))
            {
                list = new List<ProducerRef>();
                ProducersByGood[goodId] = list;
            }
            if (!list.Any(x => x.Building.Id == b.Id && x.Recipe.Id == r.Id))
                list.Add(new ProducerRef { Building = b, Recipe = r, IsGather = isGather });
        }

        private void AddConsumer(string goodId, BuildingInfo b, RecipeInfo r, ServedNeedInfo sn, bool isInst)
        {
            List<ConsumerRef> list;
            if (!ConsumersByGood.TryGetValue(goodId, out list))
            {
                list = new List<ConsumerRef>();
                ConsumersByGood[goodId] = list;
            }
            if (isInst)
            {
                if (!list.Any(x => x.IsInstitution && x.Building.Id == b.Id && x.ServedNeed.NeedId == sn.NeedId))
                    list.Add(new ConsumerRef { Building = b, ServedNeed = sn, IsInstitution = true });
            }
            else
            {
                if (!list.Any(x => !x.IsInstitution && x.Building.Id == b.Id && x.Recipe.Id == r.Id))
                    list.Add(new ConsumerRef { Building = b, Recipe = r, IsInstitution = false });
            }
        }

        private void AddNodeSource(string goodId, MapNodeInfo n, bool isExtra, double chance)
        {
            List<MapNodeSourceRef> list;
            if (!NodeSourcesByGood.TryGetValue(goodId, out list))
            {
                list = new List<MapNodeSourceRef>();
                NodeSourcesByGood[goodId] = list;
            }
            list.Add(new MapNodeSourceRef { Node = n, IsExtra = isExtra, Chance = chance });
        }

        public string GoodZh(string goodId)
        {
            if (string.IsNullOrEmpty(goodId)) return "";
            GoodInfo g;
            if (GoodsById.TryGetValue(goodId, out g)) return g.ZhName;
            if (GoodsByShortId.TryGetValue(goodId, out g)) return g.ZhName;
            return goodId;
        }

        public string GoodEn(string goodId)
        {
            if (string.IsNullOrEmpty(goodId)) return "";
            GoodInfo g;
            if (GoodsById.TryGetValue(goodId, out g)) return !string.IsNullOrEmpty(g.EnName) ? g.EnName : g.ZhName;
            if (GoodsByShortId.TryGetValue(goodId, out g)) return !string.IsNullOrEmpty(g.EnName) ? g.EnName : g.ZhName;
            return goodId;
        }

        public string GoodName(string goodId)
        {
            return Loc.Pick(GoodZh(goodId), GoodEn(goodId));
        }

        public string BuildingZh(string buildingId)
        {
            if (string.IsNullOrEmpty(buildingId)) return "";
            BuildingInfo b;
            return BuildingsById.TryGetValue(buildingId, out b) ? b.ZhName : buildingId;
        }

        public string BuildingEn(string buildingId)
        {
            if (string.IsNullOrEmpty(buildingId)) return "";
            BuildingInfo b;
            return BuildingsById.TryGetValue(buildingId, out b) ? (!string.IsNullOrEmpty(b.EnName) ? b.EnName : b.ZhName) : buildingId;
        }

        public string BuildingName(string buildingId)
        {
            return Loc.Pick(BuildingZh(buildingId), BuildingEn(buildingId));
        }

        public string RaceZh(string raceId)
        {
            if (string.IsNullOrEmpty(raceId)) return "";
            RaceInfo r;
            return RacesById.TryGetValue(raceId, out r) ? r.ZhName : raceId;
        }

        public string RaceEn(string raceId)
        {
            if (string.IsNullOrEmpty(raceId)) return "";
            RaceInfo r;
            return RacesById.TryGetValue(raceId, out r) ? (!string.IsNullOrEmpty(r.EnName) ? r.EnName : r.ZhName) : raceId;
        }

        public string RaceName(string raceId)
        {
            return Loc.Pick(RaceZh(raceId), RaceEn(raceId));
        }

        public string BiomeZh(string biomeId)
        {
            if (string.IsNullOrEmpty(biomeId)) return "";
            BiomeInfo bm;
            return BiomesById.TryGetValue(biomeId, out bm) ? bm.ZhName : biomeId;
        }

        public string BiomeEn(string biomeId)
        {
            if (string.IsNullOrEmpty(biomeId)) return "";
            BiomeInfo bm;
            return BiomesById.TryGetValue(biomeId, out bm) ? (!string.IsNullOrEmpty(bm.EnName) ? bm.EnName : bm.ZhName) : biomeId;
        }

        public string BiomeName(string biomeId)
        {
            return Loc.Pick(BiomeZh(biomeId), BiomeEn(biomeId));
        }

        public string TagZh(string tagId)
        {
            if (string.IsNullOrEmpty(tagId)) return "";
            BuildingTagInfo t;
            return TagsById.TryGetValue(tagId, out t) ? t.ZhName : tagId;
        }

        public string TagEn(string tagId)
        {
            if (string.IsNullOrEmpty(tagId)) return "";
            BuildingTagInfo t;
            return TagsById.TryGetValue(tagId, out t) ? (!string.IsNullOrEmpty(t.EnName) ? t.EnName : t.ZhName) : tagId;
        }

        public string TagName(string tagId)
        {
            return Loc.Pick(TagZh(tagId), TagEn(tagId));
        }

        public string NeedName(string needId)
        {
            if (string.IsNullOrEmpty(needId)) return "";
            NeedInfo n;
            return NeedsById.TryGetValue(needId, out n) ? n.DisplayName : needId;
        }

        public string NeedCategoryName(string categoryId)
        {
            if (string.IsNullOrEmpty(categoryId)) return "";
            foreach (var n in Needs)
            {
                if (string.Equals(n.Category, categoryId, StringComparison.OrdinalIgnoreCase))
                    return n.DisplayCategory;
            }
            return categoryId.Replace(" Need Category", "");
        }

        public string NodeName(string modelId)
        {
            var n = FindNode(modelId);
            return n != null ? n.DisplayName : modelId;
        }

        public MapNodeInfo FindNode(string modelId)
        {
            MapNodeInfo n;
            if (DepositsById.TryGetValue(modelId, out n)) return n;
            if (LakesById.TryGetValue(modelId, out n)) return n;
            if (OresById.TryGetValue(modelId, out n)) return n;
            if (SpringsById.TryGetValue(modelId, out n)) return n;
            if (TreesById.TryGetValue(modelId, out n)) return n;
            return null;
        }

        public static string StarsStr(int stars)
        {
            if (stars <= 0) return "★";
            if (stars == 1) return "★";
            if (stars == 2) return "★★";
            return "★★★";
        }

        private static NeedInfo ParseNeed(Dictionary<string, object> d)
        {
            return new NeedInfo
            {
                Id = GetStr(d, "id"),
                ZhName = GetStr(d, "zhName"),
                EnName = GetStr(d, "enName"),
                Category = GetStr(d, "category"),
                CategoryZh = GetStr(d, "categoryZh"),
                CategoryEn = GetStr(d, "categoryEn"),
                SolveHunger = GetBool(d, "solveHunger"),
                IsHouseBased = GetBool(d, "isHouseBased"),
                GoodId = GetStr(d, "goodId"),
                ResolveBonus = GetInt(d, "resolveBonus"),
                RequiresInstitution = GetBool(d, "requiresInstitution"),
                Order = GetInt(d, "order")
            };
        }

        private static RecipeInfo ParseRecipe(Dictionary<string, object> d)
        {
            var r = new RecipeInfo();
            r.Id = GetStr(d, "id");
            r.GradeLevel = GetInt(d, "gradeLevel");
            r.Stars = GetInt(d, "stars");
            r.OutputGoodId = GetStr(d, "outputGoodId");
            r.OutputAmount = GetInt(d, "outputAmount");
            r.ProductionTime = GetDouble(d, "productionTime");
            r.Tags = GetStrList(d, "tags");
            object slotsObj;
            if (d.TryGetValue("inputSlots", out slotsObj) && slotsObj is ArrayList)
            {
                foreach (var sItem in (ArrayList)slotsObj)
                {
                    if (sItem is ArrayList)
                    {
                        var slot = new List<GoodAmount>();
                        foreach (var gItem in (ArrayList)sItem)
                        {
                            var gd = gItem as Dictionary<string, object>;
                            if (gd != null)
                                slot.Add(new GoodAmount { GoodId = GetStr(gd, "goodId"), Amount = GetInt(gd, "amount") });
                        }
                        if (slot.Count > 0) r.InputSlots.Add(slot);
                    }
                }
            }
            foreach (var ex in GetDictList(d, "extraGoods"))
            {
                r.ExtraGoods.Add(new GoodChance { GoodId = GetStr(ex, "goodId"), Amount = GetInt(ex, "amount"), Chance = GetDouble(ex, "chance") });
            }
            return r;
        }

        private static void LoadNodes(Dictionary<string, object> mn, string key, string nodeType, Dictionary<string, MapNodeInfo> target)
        {
            foreach (var d in GetDictList(mn, key))
            {
                var n = new MapNodeInfo();
                n.Id = GetStr(d, "id");
                n.NodeType = nodeType;
                n.ZhName = GetStr(d, "zhName");
                n.EnName = GetStr(d, "enName");
                n.SizeType = GetInt(d, "sizeType");
                n.MinGradeLevel = GetInt(d, "minGradeLevel");
                n.Charges = GetInt(d, "charges");
                n.MainGood = GetStr(d, "mainGood");
                if (string.IsNullOrEmpty(n.MainGood)) n.MainGood = GetStr(d, "waterGood");
                n.MainAmount = GetInt(d, "mainAmount");
                foreach (var ex in GetDictList(d, "extraGoods"))
                {
                    n.ExtraGoods.Add(new GoodChance { GoodId = GetStr(ex, "goodId"), Amount = GetInt(ex, "amount"), Chance = GetDouble(ex, "chance") });
                }
                target[n.Id] = n;
            }
        }

        private static List<GoodAmount> ParseGoodAmounts(Dictionary<string, object> d, string key)
        {
            var res = new List<GoodAmount>();
            foreach (var item in GetDictList(d, key))
                res.Add(new GoodAmount { GoodId = GetStr(item, "goodId"), Amount = GetInt(item, "amount") });
            return res;
        }

        internal static string GetStr(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null) return v.ToString();
            return "";
        }

        internal static int GetInt(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null)
            {
                try { return Convert.ToInt32(v); } catch { }
            }
            return 0;
        }

        internal static double GetDouble(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null)
            {
                try { return Convert.ToDouble(v); } catch { }
            }
            return 0.0;
        }

        internal static bool GetBool(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null)
            {
                try { return Convert.ToBoolean(v); } catch { }
            }
            return false;
        }

        internal static Dictionary<string, object> GetDict(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v)) return v as Dictionary<string, object>;
            return null;
        }

        internal static List<Dictionary<string, object>> GetDictList(Dictionary<string, object> d, string key)
        {
            var res = new List<Dictionary<string, object>>();
            object v;
            if (d != null && d.TryGetValue(key, out v) && v is ArrayList)
            {
                foreach (var item in (ArrayList)v)
                {
                    var dict = item as Dictionary<string, object>;
                    if (dict != null) res.Add(dict);
                }
            }
            return res;
        }

        internal static List<string> GetStrList(Dictionary<string, object> d, string key)
        {
            var res = new List<string>();
            object v;
            if (d != null && d.TryGetValue(key, out v) && v is ArrayList)
            {
                foreach (var item in (ArrayList)v)
                {
                    if (item != null) res.Add(item.ToString());
                }
            }
            return res;
        }
    }
}
