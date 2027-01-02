using System;
using System.Collections.Generic;
using System.Linq;

namespace AtsHelper
{
    public class GoodAvailability
    {
        public double Score; // 0..1
        public string StatusTag; // 🟢 / 🟡 / 🔴
        public string Reason;
    }

    public class HealthReportItem
    {
        public string Category { get; set; }
        public string Severity { get; set; } // High, Medium, Info
        public string Title { get; set; }
        public string Detail { get; set; }
        public List<string> SuggestedBuildingIds { get; set; }

        public HealthReportItem()
        {
            SuggestedBuildingIds = new List<string>();
        }
    }

    public class DecisionEngine
    {
        private readonly GameDatabase _db;

        public DecisionEngine(GameDatabase db)
        {
            _db = db;
        }

        public GoodAvailability EvaluateGoodAvailability(string goodId, GameStateContext ctx, int depth = 0, HashSet<string> visiting = null, Dictionary<string, GoodAvailability> memo = null)
        {
            if (memo == null) memo = new Dictionary<string, GoodAvailability>(StringComparer.OrdinalIgnoreCase);
            if (depth == 0 && memo.ContainsKey(goodId)) return memo[goodId];
            if (visiting == null) visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (depth > 4 || visiting.Contains(goodId))
                return new GoodAvailability { Score = 0.0, StatusTag = "🔴", Reason = Loc.Pick("循环/过深", "Cycle/Too deep") };

            visiting.Add(goodId);
            var unlocked = ctx.EffectiveUnlockedBuildings();
            var cornerstones = ctx.EffectiveCornerstones();
            GoodAvailability best = new GoodAvailability { Score = 0.0, StatusTag = "🔴", Reason = Loc.Pick("无产线无库存", "No supply or stock") };

            // 1. Active cornerstones granting passive good
            foreach (var csId in cornerstones)
            {
                EffectInfo eff;
                if (_db.EffectsById.TryGetValue(csId, out eff))
                {
                    if ((eff.Cls == "GoodsPerMinEffectModel" || eff.Cls == "GoodsRawProductionEffectModel")
                        && eff.RelatedGoods.Contains(goodId, StringComparer.OrdinalIgnoreCase))
                    {
                        var av = new GoodAvailability { Score = 0.90, StatusTag = "🟢", Reason = Loc.Pick("基石【" + eff.ZhName + "】持续产出", "Cornerstone [" + eff.DisplayName + "] passive yield") };
                        if (av.Score > best.Score) best = av;
                    }
                }
            }

            // 2. Biome / map trees
            bool hasWoodcutter = unlocked.Contains("Woodcutters Camp") || ctx.BuiltBuildings.ContainsKey("Woodcutters Camp");
            foreach (var kv in ctx.TreeCounts)
            {
                MapNodeInfo tree;
                if (!_db.TreesById.TryGetValue(kv.Key, out tree) || kv.Value <= 0) continue;
                if (string.Equals(tree.MainGood, goodId, StringComparison.OrdinalIgnoreCase))
                {
                    var av = new GoodAvailability { Score = hasWoodcutter ? 1.0 : 0.7, StatusTag = hasWoodcutter ? "🟢" : "🟡", Reason = Loc.Pick("伐木主产(" + tree.ZhName + ")", "Woodcutting (" + tree.DisplayName + ")") };
                    if (av.Score > best.Score) best = av;
                }
                foreach (var ex in tree.ExtraGoods)
                {
                    if (string.Equals(ex.GoodId, goodId, StringComparison.OrdinalIgnoreCase))
                    {
                        double sc = hasWoodcutter ? (ex.Chance >= 0.12 ? 0.90 : 0.55) : 0.35;
                        int pct = (int)Math.Round(ex.Chance * 100);
                        var av = new GoodAvailability { Score = sc, StatusTag = sc >= 0.8 ? "🟢" : "🟡", Reason = Loc.Pick("伐木副产 " + pct + "%", "Woodcutting bonus " + pct + "%") };
                        if (av.Score > best.Score) best = av;
                    }
                }
            }
            if (ctx.TreeCounts.Count == 0 && !string.IsNullOrEmpty(ctx.BiomeId))
            {
                BiomeInfo bm;
                if (_db.BiomesById.TryGetValue(ctx.BiomeId, out bm))
                {
                    foreach (var tid in bm.Trees)
                    {
                        MapNodeInfo tree;
                        if (!_db.TreesById.TryGetValue(tid, out tree)) continue;
                        if (string.Equals(tree.MainGood, goodId, StringComparison.OrdinalIgnoreCase))
                        {
                            var av = new GoodAvailability { Score = 1.0, StatusTag = "🟢", Reason = Loc.Pick("生态树木主产", "Biome tree yield") };
                            if (av.Score > best.Score) best = av;
                        }
                        foreach (var ex in tree.ExtraGoods)
                        {
                            if (string.Equals(ex.GoodId, goodId, StringComparison.OrdinalIgnoreCase))
                            {
                                double sc = ex.Chance >= 0.12 ? 0.85 : 0.50;
                                int pct = (int)Math.Round(ex.Chance * 100);
                                var av = new GoodAvailability { Score = sc, StatusTag = sc >= 0.8 ? "🟢" : "🟡", Reason = Loc.Pick("生态树木副产 " + pct + "%", "Biome tree bonus " + pct + "%") };
                                if (av.Score > best.Score) best = av;
                            }
                        }
                    }
                }
            }

            // 3. Discovered deposits / lakes / ores / springs
            CheckNodeDict(goodId, ctx.DiscoveredDeposits, _db.DepositsById, unlocked, "GathererHut", ref best);
            CheckNodeDict(goodId, ctx.DiscoveredLakes, _db.LakesById, unlocked, "FishingHut", ref best);
            CheckNodeDict(goodId, ctx.DiscoveredOres, _db.OresById, unlocked, "Mine", ref best);
            CheckNodeDict(goodId, ctx.DiscoveredSprings, _db.SpringsById, unlocked, "Extractor", ref best);

            // 4. Rain water via Rain Catcher
            if (goodId.StartsWith("[Water]", StringComparison.OrdinalIgnoreCase))
            {
                bool hasCatcher = unlocked.Any(u => { BuildingInfo bi; return _db.BuildingsById.TryGetValue(u, out bi) && (bi.Kind == "RainCatcher" || bi.Kind == "Extractor"); });
                var av = new GoodAvailability
                {
                    Score = hasCatcher ? 1.0 : 0.55,
                    StatusTag = hasCatcher ? "🟢" : "🟡",
                    Reason = hasCatcher ? Loc.Pick("集雨/泵站稳定产出", "Rain Collector / Geyser steady yield") : Loc.Pick("待造集雨器(基础可得)", "Needs Rain Collector (readily available)")
                };
                if (av.Score > best.Score) best = av;
            }

            // 5. Farms (requires fertile soil >= 4)
            if (ctx.DiscoveredFertileSoilCount >= 4)
            {
                List<GameDatabase.ProducerRef> prods;
                if (_db.ProducersByGood.TryGetValue(goodId, out prods))
                {
                    foreach (var p in prods)
                    {
                        if (p.Building.Kind != "Farm" && !p.Building.RequiresFertileSoil) continue;
                        if (unlocked.Contains(p.Building.Id))
                        {
                            var av = new GoodAvailability { Score = 1.0, StatusTag = "🟢", Reason = Loc.Pick("【" + p.Building.ZhName + "】肥土产出(" + ctx.DiscoveredFertileSoilCount + "格)", "[" + p.Building.DisplayName + "] soil (" + ctx.DiscoveredFertileSoilCount + " tiles)") };
                            if (av.Score > best.Score) best = av;
                        }
                        else if (0.35 > best.Score)
                        {
                            best = new GoodAvailability { Score = 0.35, StatusTag = "🟡", Reason = Loc.Pick("有肥土(" + ctx.DiscoveredFertileSoilCount + "格)但缺【" + p.Building.ZhName + "】", "Soil (" + ctx.DiscoveredFertileSoilCount + " tiles), missing [" + p.Building.DisplayName + "]") };
                        }
                    }
                }
            }

            // 6. Unlocked workshops producing this good
            List<GameDatabase.ProducerRef> wProds;
            if (_db.ProducersByGood.TryGetValue(goodId, out wProds))
            {
                foreach (var p in wProds)
                {
                    if (p.IsGather || p.Building.Kind != "Workshop") continue;
                    if (!unlocked.Contains(p.Building.Id)) continue;
                    if (p.Building.RequiresFertileSoil && ctx.DiscoveredFertileSoilCount < 1) continue;
                    if (p.Recipe.InputSlots.Count == 0) continue;

                    double recipeReady = 1.0;
                    string bottleneck = null;
                    foreach (var slot in p.Recipe.InputSlots)
                    {
                        double slotBest = 0.0;
                        string slotName = "";
                        foreach (var ga in slot)
                        {
                            var subAv = EvaluateGoodAvailability(ga.GoodId, ctx, depth + 1, visiting, memo);
                            if (subAv.Score > slotBest)
                            {
                                slotBest = subAv.Score;
                                slotName = _db.GoodName(ga.GoodId);
                            }
                        }
                        if (slotBest < recipeReady)
                        {
                            recipeReady = slotBest;
                            bottleneck = slotName;
                        }
                    }

                    if (recipeReady > 0.0)
                    {
                        bool isFallback = p.Building.IsFallbackStarter();
                        double sc = isFallback ? Math.Min(0.60, recipeReady * 0.65) : recipeReady * 0.98;
                        string tag = sc >= 0.75 ? "🟢" : "🟡";
                        string reason = Loc.Pick(
                            (isFallback ? "保底1星【" : "已解锁【") + p.Building.ZhName + "】" + GameDatabase.StarsStr(p.Recipe.Stars),
                            (isFallback ? "Starter 1-star [" : "Unlocked [") + p.Building.DisplayName + "] " + GameDatabase.StarsStr(p.Recipe.Stars));
                        if (recipeReady < 0.7 && !string.IsNullOrEmpty(bottleneck))
                            reason += Loc.Pick("(上游受限:" + bottleneck + ")", " (limited by " + bottleneck + ")");
                        if (sc > best.Score)
                            best = new GoodAvailability { Score = sc, StatusTag = tag, Reason = reason };
                    }
                }
            }

            // 7. Existing storage stock fallback
            int stock = ctx.GetStorage(goodId);
            if (stock >= 30 && best.Score < 0.50)
                best = new GoodAvailability { Score = 0.50, StatusTag = "🟡", Reason = Loc.Pick("库存充足(" + stock + ")，但缺持续产线", "Good stock (" + stock + "), no steady chain") };
            else if (stock >= 15 && best.Score < 0.40)
                best = new GoodAvailability { Score = 0.40, StatusTag = "🟡", Reason = Loc.Pick("仅靠库存(" + stock + ")维持", "Stock only (" + stock + ")") };

            visiting.Remove(goodId);
            if (depth == 0) memo[goodId] = best;
            return best;
        }

        private void CheckNodeDict(
            string goodId,
            Dictionary<string, DiscoveredNodeSummary> discDict,
            Dictionary<string, MapNodeInfo> modelDict,
            HashSet<string> unlocked,
            string requiredKind,
            ref GoodAvailability best)
        {
            foreach (var kv in discDict)
            {
                if (kv.Value.Count <= 0) continue;
                MapNodeInfo node;
                if (!modelDict.TryGetValue(kv.Key, out node)) continue;

                bool isMain = string.Equals(node.MainGood, goodId, StringComparison.OrdinalIgnoreCase);
                double extraChance = 0.0;
                if (!isMain)
                {
                    var ex = node.ExtraGoods.FirstOrDefault(x => string.Equals(x.GoodId, goodId, StringComparison.OrdinalIgnoreCase));
                    if (ex == null) continue;
                    extraChance = ex.Chance;
                }

                int maxUnlockedGrade = -1;
                string bestBldgName = "";
                foreach (var bid in unlocked)
                {
                    BuildingInfo bi;
                    if (!_db.BuildingsById.TryGetValue(bid, out bi)) continue;
                    if (bi.Kind != requiredKind) continue;
                    if (requiredKind == "Mine" || requiredKind == "Extractor")
                    {
                        if (bi.GatherRecipes.Any(r => string.Equals(r.OutputGoodId, node.MainGood, StringComparison.OrdinalIgnoreCase)))
                        {
                            maxUnlockedGrade = Math.Max(maxUnlockedGrade, 3);
                            bestBldgName = bi.DisplayName;
                        }
                    }
                    else
                    {
                        foreach (var gr in bi.GatherRecipes)
                        {
                            if (string.Equals(gr.OutputGoodId, node.MainGood, StringComparison.OrdinalIgnoreCase) && gr.GradeLevel > maxUnlockedGrade)
                            {
                                maxUnlockedGrade = gr.GradeLevel;
                                bestBldgName = bi.DisplayName;
                            }
                        }
                    }
                }

                if (maxUnlockedGrade >= node.MinGradeLevel)
                {
                    double sc = isMain ? 1.0 : (extraChance >= 0.15 ? 0.85 : 0.55);
                    string rsn = Loc.Pick(
                        "【" + bestBldgName + "】采" + kv.Value.Count + "处" + (node.SizeType == 1 ? "大型" : "小型") + _db.GoodZh(node.MainGood) + (isMain ? "点" : "副产"),
                        "[" + bestBldgName + "] " + kv.Value.Count + (node.SizeType == 1 ? " Large " : " Small ") + _db.GoodEn(node.MainGood) + (isMain ? " node(s)" : " bonus"));
                    if (sc > best.Score) best = new GoodAvailability { Score = sc, StatusTag = sc >= 0.8 ? "🟢" : "🟡", Reason = rsn };
                }
                else if (maxUnlockedGrade >= 0 && 0.20 > best.Score)
                {
                    best = new GoodAvailability { Score = 0.20, StatusTag = "🟡", Reason = Loc.Pick("有" + kv.Value.Count + "处大型点，当前【" + bestBldgName + "】星级不足", kv.Value.Count + " large node(s), [" + bestBldgName + "] grade too low") };
                }
                else if (0.35 > best.Score)
                {
                    best = new GoodAvailability { Score = 0.35, StatusTag = "🟡", Reason = Loc.Pick("已探明" + kv.Value.Count + "处节点，但未解锁采集建筑", kv.Value.Count + " node(s) found, gatherer not unlocked") };
                }
            }
        }

        private Dictionary<string, List<string>> FindCurrentlyBrokenUnlockedNeeds(GameStateContext ctx, Dictionary<string, GoodAvailability> memo)
        {
            var missingMap = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            var unlocked = ctx.EffectiveUnlockedBuildings();

            foreach (var bid in unlocked)
            {
                BuildingInfo bi;
                if (!_db.BuildingsById.TryGetValue(bid, out bi) || bi.IsFallbackStarter()) continue;

                if (bi.Kind == "Workshop")
                {
                    foreach (var r in bi.Recipes)
                    {
                        foreach (var slot in r.InputSlots)
                        {
                            double slotBest = 0.0;
                            foreach (var ga in slot)
                            {
                                var av = EvaluateGoodAvailability(ga.GoodId, ctx, 0, null, memo);
                                if (av.Score > slotBest) slotBest = av.Score;
                            }
                            if (slotBest < 0.45)
                            {
                                foreach (var ga in slot)
                                {
                                    List<string> bl;
                                    if (!missingMap.TryGetValue(ga.GoodId, out bl))
                                    {
                                        bl = new List<string>();
                                        missingMap[ga.GoodId] = bl;
                                    }
                                    if (!bl.Contains(bi.DisplayName)) bl.Add(bi.DisplayName);
                                }
                            }
                        }
                    }
                }
                else if (bi.Kind == "Institution")
                {
                    foreach (var sn in bi.ServedNeeds)
                    {
                        foreach (var rg in sn.RequiredGoods)
                        {
                            var av = EvaluateGoodAvailability(rg.GoodId, ctx, 0, null, memo);
                            if (av.Score < 0.45)
                            {
                                List<string> bl;
                                if (!missingMap.TryGetValue(rg.GoodId, out bl))
                                {
                                    bl = new List<string>();
                                    missingMap[rg.GoodId] = bl;
                                }
                                if (!bl.Contains(bi.DisplayName)) bl.Add(bi.DisplayName);
                            }
                        }
                    }
                }
            }
            return missingMap;
        }

        // Helper: find active or storm-triggering negative seasonal mystery need categories
        private Dictionary<string, List<string>> GetStormMysteryRequiredCategories(GameStateContext ctx)
        {
            // needCategoryId -> list of mystery ZhNames
            var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var sm in ctx.SeasonalMysteries)
            {
                if (sm.IsPositive) continue;
                if (sm.Status != "CurrentlyActive" && sm.Status != "WillTriggerInStorm" && sm.Status != "NearTrigger") continue;
                SeasonalEffectInfo sei;
                if (!_db.SeasonalEffectsById.TryGetValue(sm.ModelId, out sei)) continue;
                string lbl = sei.DisplayName + (sm.Status == "NearTrigger" ? Loc.Pick("(接近触发)", " (Near Trigger)") : "");
                foreach (var cat in sei.RequiredNeedCategories)
                {
                    List<string> list;
                    if (!map.TryGetValue(cat, out list))
                    {
                        list = new List<string>();
                        map[cat] = list;
                    }
                    if (!list.Contains(lbl)) list.Add(lbl);
                }
            }
            return map;
        }

        // Helper: find goods needed by unresolved active glade events that are currently short in stock
        private Dictionary<string, List<string>> GetActiveEventMissingGoods(GameStateContext ctx)
        {
            // goodId -> list of event ZhNames
            var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var ar in ctx.ActiveRelics)
            {
                RelicInfo ri;
                if (!_db.RelicsById.TryGetValue(ar.ModelId, out ri)) continue;
                if (!string.IsNullOrEmpty(ri.RuinBuildingId)) continue; // skip ruins here
                foreach (var dec in ri.Decisions)
                {
                    foreach (var slot in dec.RequiredSlots)
                    {
                        // Is any alternative in this slot sufficiently stocked?
                        bool slotMet = slot.Any(ga => ctx.GetStorage(ga.GoodId) >= ga.Amount);
                        if (slotMet) continue;
                        foreach (var ga in slot)
                        {
                            List<string> list;
                            if (!map.TryGetValue(ga.GoodId, out list))
                            {
                                list = new List<string>();
                                map[ga.GoodId] = list;
                            }
                            string tag = ri.DisplayName + (ri.DangerLevel >= 2 ? Loc.Pick("[高危]", " [High Danger]") : "");
                            if (!list.Contains(tag)) list.Add(tag);
                        }
                    }
                }
            }
            return map;
        }

        private static bool BiomeHasNaturalSoil(BiomeInfo biome)
        {
            if (biome == null) return true;
            if (string.IsNullOrEmpty(biome.SoilGradeZh)) return true;
            return !string.Equals(biome.SoilGradeZh.Trim(), "无", StringComparison.OrdinalIgnoreCase);
        }

        private static bool CanMapSpawnFertileSoil(BiomeInfo biome, GameStateContext ctx)
        {
            if (ctx != null && ctx.GrassAmountRatio <= 0.01) return false;
            return BiomeHasNaturalSoil(biome);
        }

        private bool BiomeCanSpawnNodeForGood(BiomeInfo biome, string kind, string goodId, GameStateContext ctx)
        {
            if (biome == null || string.IsNullOrEmpty(goodId)) return true;
            if (kind == "Mine")
            {
                if (biome.Ores == null || biome.Ores.Count == 0) return false;
                foreach (var oid in biome.Ores)
                {
                    MapNodeInfo node;
                    if (_db.OresById.TryGetValue(oid, out node) && string.Equals(node.MainGood, goodId, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                return false;
            }
            if (kind == "FishingHut")
            {
                if (biome.Deposits == null) return false;
                foreach (var did in biome.Deposits)
                {
                    MapNodeInfo node;
                    if (_db.LakesById.TryGetValue(did, out node) && string.Equals(node.MainGood, goodId, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                return false;
            }
            if (kind == "GathererHut")
            {
                if (biome.Deposits == null) return false;
                foreach (var did in biome.Deposits)
                {
                    MapNodeInfo node;
                    if (_db.DepositsById.TryGetValue(did, out node) && string.Equals(node.MainGood, goodId, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                return false;
            }
            if (kind == "Extractor")
            {
                if (ctx != null && ctx.IsSpringsBlocked) return false;
                return biome.Springs != null && biome.Springs.Count > 0;
            }
            return true;
        }

        public EvaluationResult EvaluateBuilding(string buildingId, GameStateContext ctx)
        {
            BuildingInfo b;
            if (!_db.BuildingsById.TryGetValue(buildingId, out b))
            {
                return new EvaluationResult { ItemType = "Building", ItemId = buildingId, Title = buildingId, TotalScore = 0, Tier = "D", TierColorHex = "#E74C3C" };
            }

            var res = new EvaluationResult
            {
                ItemType = "Building",
                ItemId = b.Id,
                Title = b.DisplayName,
                Subtitle = Loc.IsEn ? b.KindName : (b.EnName + " · " + b.KindZh)
            };

            var unlocked = ctx.EffectiveUnlockedBuildings();
            var memo = new Dictionary<string, GoodAvailability>(StringComparer.OrdinalIgnoreCase);
            var brokenUpstreamMap = FindCurrentlyBrokenUnlockedNeeds(ctx, memo);
            var mysteryNeedsMap = GetStormMysteryRequiredCategories(ctx);
            var eventMissingGoods = GetActiveEventMissingGoods(ctx);

            // 5D Scoring (Total = 100):
            double upstreamScore = 0;   // 0..30  Upstream & Terrain/Spring Feasibility
            double downstreamScore = 0; // 0..28  Downstream Value, Reverse Rescue & Race Resolve
            double contextCrisis = 0;   // 0..18  Weather Mysteries, Glade Events, Fuel/Food/Blight/Biome
            double synergyScore = 0;    // 0..14  Stacked +X Bonuses, Trade Locks, Race Specs, Cornerstones
            double scarcityScore = 0;   // 0..10  Rarity & Star Upgrade

            bool alreadyOwned = unlocked.Contains(b.Id);
            bool hasFreeRuin = !alreadyOwned && ctx.DiscoveredRuinedBuildings.Contains(b.Id);
            if (alreadyOwned)
                res.Warnings.Add(Loc.Pick("⚪ 当前本局已解锁该建筑（重复获取无额外意义）", "⚪ Already unlocked in this settlement (duplicate pick)"));
            if (hasFreeRuin)
            {
                res.IsBrokenChain = true;
                res.Warnings.Add(Loc.Pick(
                    "🔴 废墟防重选：当前已开辟空地中已有可修复的【" + b.ZhName + "】废墟！直接用建材修复即可，无需浪费蓝图！",
                    "🔴 Ruin Alert: A repairable [" + b.DisplayName + "] ruin is already discovered! Rebuild it instead of wasting a blueprint."));
            }

            var visibleTags = new List<string>();
            foreach (var tid in b.Tags)
            {
                var tname = _db.TagName(tid);
                if (!string.IsNullOrEmpty(tname) && !tname.StartsWith("Hearth_")) visibleTags.Add(tname);
            }
            if (b.RequiresFertileSoil) visibleTags.Add(Loc.Pick("需肥沃土壤", "Requires Fertile Soil"));
            if (b.RequiresSpring) visibleTags.Add(Loc.Pick("需间歇泉", "Requires Geyser"));
            res.TagSummary = string.Join(" / ", visibleTags);

            // Hard Terrain / Spring Check BEFORE Workshop/Farm logic!
            BiomeInfo currentBiome = null;
            if (!string.IsNullOrEmpty(ctx.BiomeId))
                _db.BiomesById.TryGetValue(ctx.BiomeId, out currentBiome);

            bool terrainBlocked = false;
            bool soilIsPotential = false;
            double soilPotentialScore = 0.0;
            if (b.RequiresFertileSoil)
            {
                int soil = ctx.DiscoveredFertileSoilCount;
                if (soil <= 0)
                {
                    bool isPoroBiome = string.Equals(ctx.BiomeId, "Poro Biome", StringComparison.OrdinalIgnoreCase);
                    if (ctx.GrassAmountRatio <= 0.01)
                    {
                        terrainBlocked = true;
                        res.IsBrokenChain = true;
                        res.Warnings.Add(Loc.Pick(
                            "🔴 地图修正无肥沃土壤：本局肥沃土壤倍率已归零，农田/温室无法运作！",
                            "🔴 Map Modifier (No Fertile Soil): Soil spawn multiplier is 0; farms/greenhouses cannot operate!"));
                    }
                    else if (isPoroBiome && ctx.Year <= 2)
                    {
                        soilIsPotential = true;
                        soilPotentialScore = 13.0;
                        res.Warnings.Add(Loc.Pick(
                            "🟡 竹林平原特性：无天然肥土，可通过照料【巨型羽喙兽】产肥手动铺设沃土（享【农夫的骄傲】农庄双倍加成）",
                            "🟡 Bamboo Flats: No natural soil; feed the Fluffbeak to produce fertilizer and lay soil (benefits from Farmer's Pride bonus)"));
                    }
                    else
                    {
                        bool hasNaturalSoil = CanMapSpawnFertileSoil(currentBiome, ctx);
                        if (hasNaturalSoil && ctx.Year <= 2)
                        {
                            soilIsPotential = true;
                            bool isLowSoil = (currentBiome != null && !string.IsNullOrEmpty(currentBiome.SoilGradeZh) && currentBiome.SoilGradeZh.Contains("少量"));
                            soilPotentialScore = isLowSoil ? 11.0 : 18.0;
                            string bName = currentBiome != null ? currentBiome.DisplayName : _db.BiomeName(ctx.BiomeId);
                            string sGrade = (currentBiome != null && !string.IsNullOrEmpty(currentBiome.DisplaySoilGrade)) ? currentBiome.DisplaySoilGrade : Loc.Pick("平均数量", "Average");
                            res.Warnings.Add(Loc.Pick(
                                "🟡 开荒潜力：初始空地暂无肥土，但【" + bName + "】开空地极易刷出肥沃土壤（" + sGrade + "）",
                                "🟡 Early Potential: No soil yet, but [" + bName + "] glades frequently spawn fertile soil (" + sGrade + ")"));
                        }
                        else
                        {
                            terrainBlocked = true;
                            res.IsBrokenChain = true;
                            if (!hasNaturalSoil)
                            {
                                string bName = currentBiome != null ? currentBiome.DisplayName : _db.BiomeName(ctx.BiomeId);
                                res.Warnings.Add(Loc.Pick(
                                    "🔴 生态无土：【" + bName + "】天然肥沃土壤为“无”，当前已探明 0 格，不建议强行抓取！",
                                    "🔴 Barren Biome: [" + bName + "] has no natural fertile soil (0 tiles discovered). Avoid picking!"));
                            }
                            else
                            {
                                res.Warnings.Add(Loc.Pick(
                                    "🔴 地形硬限制：该建筑只能建造在【肥沃土壤】上，当前已探明肥沃土壤为 0 格！",
                                    "🔴 Terrain Lock: Requires Fertile Soil, but 0 tiles have been discovered!"));
                            }
                        }
                    }
                }
                else if (soil < 6)
                {
                    res.Warnings.Add(Loc.Pick(
                        "🟡 已探明肥沃土壤仅 " + soil + " 格，建造/产能受限",
                        "🟡 Only " + soil + " fertile soil tiles discovered; capacity is limited"));
                }
                else
                {
                    res.Pros.Add(Loc.Pick(
                        "🟢 已探明肥沃土壤 " + soil + " 格，满足地形建造要求",
                        "🟢 " + soil + " fertile soil tiles discovered"));
                }
            }
            if (b.RequiresSpring)
            {
                int springCount = ctx.DiscoveredSprings.Values.Sum(x => x.Count);
                if (springCount <= 0)
                {
                    terrainBlocked = true;
                    res.IsBrokenChain = true;
                    if (ctx.IsSpringsBlocked)
                        res.Warnings.Add(Loc.Pick(
                            "🔴 地图特性【旱地】：本局没有雨水间歇泉，切勿选择！",
                            "🔴 Map Modifier [Barren Lands / Dry]: No rainwater geysers on this map!"));
                    else
                        res.Warnings.Add(Loc.Pick(
                            "🔴 地形硬限制：【间歇泉泵】必须建在已发现的雨水间歇泉上，当前已探明 0 处！",
                            "🔴 Terrain Lock: Geyser Pump requires a discovered rainwater geyser (0 found)!"));
                }
                else
                {
                    var sNames = ctx.DiscoveredSprings.Keys.Select(k => _db.NodeName(k)).ToArray();
                    res.Pros.Add(Loc.Pick(
                        "🟢 已探明 " + springCount + " 处间歇泉：" + string.Join("、", sNames),
                        "🟢 " + springCount + " geyser(s) discovered: " + string.Join(", ", sNames)));
                }
            }

            // Kind-specific Evaluation
            if (b.Kind == "Workshop")
            {
                var readyList = new List<double>();
                int nonBrokenCount = 0;
                foreach (var r in b.Recipes)
                {
                    var diag = new RecipeDiagLine
                    {
                        RecipeId = r.Id,
                        OutputGoodId = r.OutputGoodId,
                        OutputGoodZh = _db.GoodName(r.OutputGoodId),
                        Stars = r.Stars,
                        OutputAmount = r.OutputAmount,
                        ProductionTime = r.ProductionTime,
                        Readiness = 1.0
                    };

                    if (terrainBlocked)
                    {
                        diag.Readiness = 0.0;
                        diag.IsBroken = true;
                        diag.StatusText = Loc.Pick("🔴 地形受限无法建造", "🔴 Blocked by terrain");
                    }
                    else
                    {
                        foreach (var slot in r.InputSlots)
                        {
                            double bestSlotScore = -1;
                            string bestSlotText = "";
                            string bestGoodId = "";
                            foreach (var ga in slot)
                            {
                                var av = EvaluateGoodAvailability(ga.GoodId, ctx, 0, null, memo);
                                if (av.Score > bestSlotScore)
                                {
                                    bestSlotScore = av.Score;
                                    bestGoodId = ga.GoodId;
                                    bestSlotText = av.StatusTag + _db.GoodName(ga.GoodId) + "×" + ga.Amount;
                                }
                            }
                            if (slot.Count > 1)
                            {
                                var allNames = slot.Select(x => _db.GoodName(x.GoodId)).ToArray();
                                bestSlotText += Loc.Pick(" (可选:", " (or: ") + string.Join("/", allNames.Take(3)) + (allNames.Length > 3 ? "…" : "") + ")";
                            }
                            diag.SlotDetails.Add(bestSlotText);
                            if (bestSlotScore < 0.36)
                            {
                                diag.IsBroken = true;
                                diag.MissingSlotGoods.Add(bestGoodId);
                            }
                            if (bestSlotScore < diag.Readiness) diag.Readiness = bestSlotScore;
                        }
                    }

                    if (diag.IsBroken && !terrainBlocked)
                    {
                        diag.StatusText = Loc.Pick("🔴 断链缺原料", "🔴 Missing input");
                        var missNames = diag.MissingSlotGoods.Select(g => _db.GoodName(g)).Distinct().ToList();
                        res.Warnings.Add(Loc.Pick(
                            "🔴 断链警告：[" + diag.OutputGoodZh + GameDatabase.StarsStr(diag.Stars) + "] 缺少上游【" + string.Join(" / ", missNames) + "】",
                            "🔴 Broken Chain: [" + diag.OutputGoodZh + " " + GameDatabase.StarsStr(diag.Stars) + "] missing [" + string.Join(" / ", missNames) + "]"));
                        foreach (var mg in diag.MissingSlotGoods.Distinct())
                        {
                            List<GameDatabase.ProducerRef> mProds;
                            if (_db.ProducersByGood.TryGetValue(mg, out mProds))
                            {
                                var names = mProds.Where(p => !p.Building.IsFallbackStarter()).Select(p => p.Building.DisplayName).Distinct().Take(3).ToArray();
                                if (names.Length > 0)
                                    res.Warnings.Add(Loc.Pick(
                                        "   ↳ 建议补齐【" + _db.GoodZh(mg) + "】来源：" + string.Join("、", names),
                                        "   ↳ Consider [" + _db.GoodEn(mg) + "] source: " + string.Join(", ", names)));
                            }
                        }
                    }
                    else if (!diag.IsBroken && diag.Readiness >= 0.75)
                    {
                        nonBrokenCount++;
                        diag.StatusText = Loc.Pick("🟢 原料闭环", "🟢 Chain complete");
                        res.Pros.Add(Loc.Pick(
                            "🟢 [" + diag.OutputGoodZh + GameDatabase.StarsStr(diag.Stars) + "] 原料闭环：" + string.Join(" + ", diag.SlotDetails),
                            "🟢 [" + diag.OutputGoodZh + " " + GameDatabase.StarsStr(diag.Stars) + "] ready: " + string.Join(" + ", diag.SlotDetails)));
                    }
                    else if (!diag.IsBroken)
                    {
                        nonBrokenCount++;
                        diag.StatusText = Loc.Pick("🟡 暂靠库存/保底", "🟡 Stock/starter only");
                    }

                    readyList.Add(diag.Readiness);
                    res.RecipeDiags.Add(diag);
                }

                readyList.Sort((a, c) => c.CompareTo(a));
                if (readyList.Count > 0 && !terrainBlocked)
                {
                    double top1 = readyList[0];
                    double top2 = readyList.Count > 1 ? readyList[1] : top1 * 0.6;
                    upstreamScore = Math.Min(30.0, (top1 * 0.65 + top2 * 0.35) * 30.0);
                    if (soilIsPotential)
                        upstreamScore = Math.Min(upstreamScore, soilPotentialScore);
                }
                if (b.Recipes.Count > 0 && nonBrokenCount == 0 && !soilIsPotential)
                    res.IsBrokenChain = true;

                EvaluateOutputsDownstreamAndContext(b, b.Recipes, ctx, unlocked, brokenUpstreamMap, mysteryNeedsMap, eventMissingGoods, res, ref downstreamScore, ref contextCrisis, ref synergyScore, ref scarcityScore);
            }
            else if (b.Kind == "GathererHut" || b.Kind == "FishingHut" || b.Kind == "Mine" || b.Kind == "Extractor")
            {
                int totalUsableNodes = 0;
                int totalBigUnlocked = 0;
                int totalBlockedNodes = 0;
                foreach (var gr in b.GatherRecipes)
                {
                    var nodeDict = b.Kind == "FishingHut" ? ctx.DiscoveredLakes
                        : (b.Kind == "Mine" ? ctx.DiscoveredOres
                        : (b.Kind == "Extractor" ? ctx.DiscoveredSprings : ctx.DiscoveredDeposits));
                    var modelDict = b.Kind == "FishingHut" ? _db.LakesById
                        : (b.Kind == "Mine" ? _db.OresById
                        : (b.Kind == "Extractor" ? _db.SpringsById : _db.DepositsById));
                    int matchedCount = 0;
                    int bigUnlockedHere = 0;
                    int matchedCharges = 0;
                    foreach (var kv in nodeDict)
                    {
                        MapNodeInfo node;
                        if (!modelDict.TryGetValue(kv.Key, out node) || kv.Value.Count <= 0) continue;
                        if (!string.Equals(node.MainGood, gr.OutputGoodId, StringComparison.OrdinalIgnoreCase)) continue;
                        if (b.Kind == "Mine" || b.Kind == "Extractor" || gr.GradeLevel >= node.MinGradeLevel)
                        {
                            matchedCount += kv.Value.Count;
                            matchedCharges += kv.Value.TotalCharges;
                            if (node.SizeType == 1) bigUnlockedHere += kv.Value.Count;
                        }
                        else
                        {
                            totalBlockedNodes += kv.Value.Count;
                        }
                    }
                    totalUsableNodes += matchedCount;
                    totalBigUnlocked += bigUnlockedHere;

                    var diag = new RecipeDiagLine
                    {
                        RecipeId = gr.Id,
                        OutputGoodId = gr.OutputGoodId,
                        OutputGoodZh = _db.GoodName(gr.OutputGoodId),
                        Stars = gr.Stars,
                        OutputAmount = gr.OutputAmount,
                        ProductionTime = gr.ProductionTime,
                        Readiness = matchedCount > 0 ? 1.0 : 0.0,
                        IsBroken = (matchedCount == 0),
                        StatusText = matchedCount > 0
                            ? Loc.Pick("🟢 已探明 " + matchedCount + " 处可采" + (matchedCharges > 0 ? "(" + matchedCharges + "次)" : ""), "🟢 " + matchedCount + " node(s)" + (matchedCharges > 0 ? " (" + matchedCharges + " charges)" : ""))
                            : Loc.Pick("🔴 已探明 0 处", "🔴 0 discovered")
                    };
                    if (bigUnlockedHere > 0)
                        res.Pros.Add(Loc.Pick(
                            "🟢 解锁 " + bigUnlockedHere + " 处大型【" + diag.OutputGoodZh + "】节点！",
                            "🟢 Unlocks " + bigUnlockedHere + " large [" + diag.OutputGoodZh + "] node(s)!"));
                    else if (matchedCount > 0)
                        res.Pros.Add(Loc.Pick(
                            "🟢 当前地图有 " + matchedCount + " 处【" + diag.OutputGoodZh + "】节点可采",
                            "🟢 " + matchedCount + " [" + diag.OutputGoodZh + "] node(s) ready to gather"));
                    res.RecipeDiags.Add(diag);
                }

                if (totalUsableNodes > 0)
                    upstreamScore = Math.Min(30.0, 20.0 + totalBigUnlocked * 5.0 + Math.Min(6.0, totalUsableNodes * 2.0));
                else
                {
                    bool canSpawnAny = false;
                    if (ctx.Year <= 2 && !terrainBlocked && b.Kind != "Extractor")
                    {
                        foreach (var gr in b.GatherRecipes)
                        {
                            if (BiomeCanSpawnNodeForGood(currentBiome, b.Kind, gr.OutputGoodId, ctx))
                            {
                                canSpawnAny = true;
                                break;
                            }
                        }
                    }

                    if (canSpawnAny)
                    {
                        upstreamScore = totalBlockedNodes > 0 ? 15.0 : 12.0;
                        string bName = currentBiome != null ? currentBiome.DisplayName : _db.BiomeName(ctx.BiomeId);
                        res.Warnings.Add(Loc.Pick(
                            "🟡 赌图提示：当前已开区域暂无对应节点，但【" + bName + "】后续空地可刷新，需开空地寻找",
                            "🟡 Speculative: No discovered nodes yet, but [" + bName + "] glades can spawn them"));
                        for (int di = 0; di < res.RecipeDiags.Count; di++)
                        {
                            var rd = res.RecipeDiags[di];
                            if (BiomeCanSpawnNodeForGood(currentBiome, b.Kind, rd.OutputGoodId, ctx))
                            {
                                rd.Readiness = 0.45;
                                rd.IsBroken = false;
                                rd.StatusText = Loc.Pick("🟡 待开空地寻找", "🟡 Open glades to find");
                            }
                        }
                    }
                    else
                    {
                        upstreamScore = totalBlockedNodes > 0 ? 4.0 : 0.0;
                        res.IsBrokenChain = true;
                        if (!terrainBlocked)
                        {
                            bool biomeImpossible = !b.GatherRecipes.Any(gr => BiomeCanSpawnNodeForGood(currentBiome, b.Kind, gr.OutputGoodId, ctx));
                            if (biomeImpossible && currentBiome != null && b.Kind != "Extractor")
                                res.Warnings.Add(Loc.Pick(
                                    "🔴 生态绝产：【" + currentBiome.ZhName + "】不刷新该建筑对应的资源节点，请勿选择！",
                                    "🔴 Impossible in Biome: [" + currentBiome.DisplayName + "] never spawns these nodes!"));
                            else
                                res.Warnings.Add(Loc.Pick(
                                    "🔴 断链警告：当前已探明区域没有该建筑可开采的资源节点！",
                                    "🔴 Broken Chain: No gatherable nodes discovered for this building!"));
                        }
                    }
                }

                EvaluateOutputsDownstreamAndContext(b, b.GatherRecipes, ctx, unlocked, brokenUpstreamMap, mysteryNeedsMap, eventMissingGoods, res, ref downstreamScore, ref contextCrisis, ref synergyScore, ref scarcityScore);
                if (totalBigUnlocked > 0) scarcityScore = Math.Min(10.0, scarcityScore + 4.0);
            }
            else if (b.Kind == "Farm")
            {
                int soil = ctx.DiscoveredFertileSoilCount;
                if (soil >= 6) upstreamScore = Math.Min(30.0, 22.0 + Math.Min(8.0, (soil - 6) * 0.5));
                else if (soil > 0) upstreamScore = 10.0;
                else if (soilIsPotential) upstreamScore = soilPotentialScore;
                else upstreamScore = 0.0;

                foreach (var gr in b.GatherRecipes)
                {
                    double rdy = soil >= 6 ? 1.0 : (soil > 0 ? 0.5 : (soilIsPotential ? (soilPotentialScore >= 15.0 ? 0.65 : 0.45) : 0.0));
                    bool isBrk = (soil == 0 && !soilIsPotential);
                    string stTxt = soil >= 6 ? Loc.Pick("🟢 肥沃土壤充足", "🟢 Fertile soil ready")
                        : (soil > 0 ? Loc.Pick("🟡 土壤偏少", "🟡 Limited soil")
                        : (soilIsPotential ? Loc.Pick("🟡 待开空地找肥土(" + (currentBiome != null ? currentBiome.SoilGradeZh : "未知") + ")", "🟡 Seek fertile soil in glades (" + (currentBiome != null ? currentBiome.DisplaySoilGrade : "Unknown") + ")") : Loc.Pick("🔴 无肥沃土壤", "🔴 No fertile soil")));
                    res.RecipeDiags.Add(new RecipeDiagLine
                    {
                        RecipeId = gr.Id,
                        OutputGoodId = gr.OutputGoodId,
                        OutputGoodZh = _db.GoodName(gr.OutputGoodId),
                        Stars = gr.Stars,
                        OutputAmount = gr.OutputAmount,
                        ProductionTime = gr.ProductionTime,
                        Readiness = rdy,
                        IsBroken = isBrk,
                        StatusText = stTxt
                    });
                }
                EvaluateOutputsDownstreamAndContext(b, b.GatherRecipes, ctx, unlocked, brokenUpstreamMap, mysteryNeedsMap, eventMissingGoods, res, ref downstreamScore, ref contextCrisis, ref synergyScore, ref scarcityScore);
            }
            else if (b.Kind == "Institution")
            {
                int servedRaceCount = 0;
                int totalPop = Math.Max(1, ctx.TotalPopulation);
                int coveredPop = 0;
                double readySum = 0;
                int needCnt = Math.Max(1, b.ServedNeeds.Count);

                foreach (var sn in b.ServedNeeds)
                {
                    double bestGoodReady = 1.0;
                    string goodLabel = "";
                    if (sn.RequiredGoods.Count > 0)
                    {
                        bestGoodReady = 0.0;
                        foreach (var rg in sn.RequiredGoods)
                        {
                            var av = EvaluateGoodAvailability(rg.GoodId, ctx, 0, null, memo);
                            if (av.Score > bestGoodReady)
                            {
                                bestGoodReady = av.Score;
                                goodLabel = av.StatusTag + _db.GoodName(rg.GoodId);
                            }
                        }
                    }
                    readySum += bestGoodReady;

                    int matchHere = 0;
                    foreach (var kv in ctx.RacePopulation)
                    {
                        RaceInfo ri;
                        if (kv.Value <= 0 || !_db.RacesById.TryGetValue(kv.Key, out ri)) continue;
                        if (ri.Needs.Any(n => string.Equals(n.Id, sn.NeedId, StringComparison.OrdinalIgnoreCase)))
                        {
                            matchHere++;
                            coveredPop += kv.Value;
                            RaceLiveState rls;
                            if (ctx.RaceStates.TryGetValue(kv.Key, out rls) && bestGoodReady >= 0.45)
                            {
                                if (rls.ProjectedStormResolve <= 2.0 || rls.LeavingProgress > 0)
                                {
                                    downstreamScore += 5.0;
                                    res.Pros.Add(Loc.Pick(
                                        "🚨 稳士气救急：为风暴危机的【" + ri.ZhName + "】提供【" + sn.NeedZh + "】服务！",
                                        "🚨 Resolve Rescue: Provides [" + sn.DisplayNeed + "] service for at-risk [" + ri.DisplayName + "]!"));
                                }
                                else if (!ctx.IsResolveReputationLocked && rls.GapToRepThreshold > 0 && rls.GapToRepThreshold <= 10.0)
                                {
                                    downstreamScore += 5.0;
                                    res.Pros.Add(Loc.Pick(
                                        "🏆 冲声望突破口：【" + ri.ZhName + "】距阈值差 " + rls.GapToRepThreshold.ToString("0.0") + "，配合【" + sn.NeedZh + "】极易爆声望！",
                                        "🏆 Rep Push: [" + ri.DisplayName + "] is " + rls.GapToRepThreshold.ToString("0.0") + " below threshold; [" + sn.DisplayNeed + "] unlocks easy Rep!"));
                                }
                            }
                        }
                    }
                    servedRaceCount += matchHere;

                    var diag = new RecipeDiagLine
                    {
                        RecipeId = sn.NeedId,
                        OutputGoodZh = Loc.Pick(sn.NeedZh + "服务", sn.DisplayNeed + " Service"),
                        Stars = 2,
                        Readiness = bestGoodReady,
                        IsBroken = (bestGoodReady < 0.36),
                        StatusText = bestGoodReady >= 0.75
                            ? Loc.Pick("🟢 消耗品闭环 " + goodLabel, "🟢 Supplied " + goodLabel)
                            : (bestGoodReady < 0.36 ? Loc.Pick("🔴 缺消耗品 " + goodLabel, "🔴 Missing " + goodLabel) : Loc.Pick("🟡 暂靠库存 " + goodLabel, "🟡 Stock only " + goodLabel))
                    };
                    res.RecipeDiags.Add(diag);
                }

                upstreamScore = Math.Min(30.0, (readySum / needCnt) * 30.0);
                if (readySum == 0) res.IsBrokenChain = true;
                downstreamScore = Math.Min(28.0, downstreamScore + servedRaceCount * 6.0 + (coveredPop / (double)totalPop) * 8.0);
                scarcityScore = 8.0;

                // Storm mystery check for Services category
                List<string> svcMysteries;
                if (mysteryNeedsMap.TryGetValue("Services Need Category", out svcMysteries) && readySum > 0)
                {
                    contextCrisis += 11.0;
                    res.Pros.Add(Loc.Pick(
                        "⛈️ 抵御风暴谜团【" + string.Join("、", svcMysteries) + "】：提供所需【服务】豁免惩罚！",
                        "⛈️ Counters Storm Mystery [" + string.Join(", ", svcMysteries) + "] via [Services] need!"));
                }
            }
            else if (b.Kind == "House")
            {
                upstreamScore = 26.0;
                int matchedPop = 0;
                foreach (var rId in b.HousingRaces)
                {
                    int pop;
                    if (ctx.RacePopulation.TryGetValue(rId, out pop) && pop > 0)
                    {
                        matchedPop += pop;
                        res.Pros.Add(Loc.Pick(
                            "🟢 匹配本局种族【" + _db.RaceZh(rId) + "】(" + pop + "人)",
                            "🟢 Houses active species [" + _db.RaceEn(rId) + "] (" + pop + ")"));
                    }
                }
                downstreamScore = matchedPop > 0 ? Math.Min(24.0, 12.0 + matchedPop * 0.6) : 2.0;
                if (matchedPop == 0)
                {
                    res.IsBrokenChain = true;
                    res.Warnings.Add(Loc.Pick("🔴 种族不匹配：本局没有该住房对应的种族！", "🔴 Species Mismatch: Required species not present!"));
                }
                else
                {
                    List<string> hMysteries;
                    if (mysteryNeedsMap.TryGetValue("Housing Need Category", out hMysteries))
                    {
                        contextCrisis += 9.0;
                        res.Pros.Add(Loc.Pick(
                            "⛈️ 抵御风暴谜团【" + string.Join("、", hMysteries) + "】：满足所需【住所】条件！",
                            "⛈️ Counters Storm Mystery [" + string.Join(", ", hMysteries) + "] via [Housing] need!"));
                    }
                }
                scarcityScore = matchedPop > 0 ? 7.0 : 1.0;
            }
            else if (b.Kind == "BlightPost")
            {
                upstreamScore = 28.0;
                downstreamScore = (ctx.IsBlightActive || ctx.TotalActiveCysts > 0) ? 24.0 : 10.0;
                if (ctx.IsBlightActive || ctx.TotalActiveCysts > 0)
                {
                    contextCrisis += 15.0;
                    res.Pros.Add(Loc.Pick(
                        "🦠 枯萎病危机救急：当前活跃孢子 " + ctx.TotalActiveCysts + " 个，急需净化之火！",
                        "🦠 Blightrot Crisis: " + ctx.TotalActiveCysts + " active cysts, Purging Fire needed!"));
                }
                scarcityScore = 6.0;
            }
            else if (b.Kind == "RainCatcher")
            {
                upstreamScore = 30.0;
                downstreamScore = 18.0;
                scarcityScore = b.Id.Contains("Advanced") ? 9.0 : 5.0;
                res.Pros.Add(Loc.Pick(
                    "🟢 雨水全地形通用，随时配合雨朋克引擎加速生产与提士气",
                    "🟢 Universal rainwater source for Rain Engines & comfort resolve"));
            }

            // Synergy: Race building tag specializations (with live comfortable resolve value!)
            foreach (var kv in ctx.RacePopulation)
            {
                if (kv.Value <= 0) continue;
                RaceInfo ri;
                if (!_db.RacesById.TryGetValue(kv.Key, out ri)) continue;
                foreach (var ch in ri.Characteristics)
                {
                    if (b.Tags.Contains(ch.TagId, StringComparer.OrdinalIgnoreCase))
                    {
                        synergyScore += 4.0;
                        string desc = ch.BonusDesc.Contains("舒适")
                            ? Loc.Pick("舒适(+" + ctx.ComfortableJobBonusResolve + "士气)", "Comfort (+" + ctx.ComfortableJobBonusResolve + " Resolve)")
                            : ch.DisplayBonusDesc;
                        res.Pros.Add(Loc.Pick(
                            "✨ 契合【" + ri.ZhName + "】专精：" + ch.TagZh + "（" + desc + "）",
                            "✨ Matches [" + ri.DisplayName + "] spec: " + ch.DisplayTag + " (" + desc + ")"));
                    }
                }
            }

            // Building-specific live bonuses from save.effects
            double bProdB;
            if (ctx.BuildingProductionBonus.TryGetValue(b.Id, out bProdB) && bProdB > 0)
            {
                synergyScore += 5.0;
                res.Pros.Add(Loc.Pick(
                    "⚡ 局内建筑产量加成：当前+" + Math.Round(bProdB * 100) + "%！",
                    "⚡ Active building yield bonus: +" + Math.Round(bProdB * 100) + "%!"));
            }
            double bExtraB;
            if (ctx.BuildingExtraProdBonus.TryGetValue(b.Id, out bExtraB) && bExtraB > 0)
            {
                synergyScore += 4.0;
                res.Pros.Add(Loc.Pick(
                    "⚡ 局内双倍暴击加成：当前+" + Math.Round(bExtraB * 100) + "%！",
                    "⚡ Active double yield bonus: +" + Math.Round(bExtraB * 100) + "%!"));
            }

            // Active cornerstones linked to this building
            foreach (var csId in ctx.EffectiveCornerstones())
            {
                EffectInfo eff;
                if (!_db.EffectsById.TryGetValue(csId, out eff)) continue;
                bool hitBldg = eff.RelatedBuildings.Contains(b.Id, StringComparer.OrdinalIgnoreCase);
                bool hitGood = b.Recipes.Any(r => eff.RelatedGoods.Contains(r.OutputGoodId, StringComparer.OrdinalIgnoreCase))
                    || b.GatherRecipes.Any(r => eff.RelatedGoods.Contains(r.OutputGoodId, StringComparer.OrdinalIgnoreCase));
                if (hitBldg || hitGood)
                {
                    synergyScore += hitBldg ? 6.0 : 3.0;
                    res.Pros.Add(Loc.Pick(
                        "✨ 联动已激活基石【" + eff.ZhName + "】",
                        "✨ Synergizes with cornerstone [" + eff.DisplayName + "]"));
                }
            }

            // Active Queen's Orders matching building or served needs (includes auto-picked orders!)
            var activeOrderIds = ctx.EffectiveActiveOrderIds();
            foreach (var oid in activeOrderIds)
            {
                OrderInfo oi;
                if (!_db.OrdersById.TryGetValue(oid, out oi)) continue;
                if (oi.RelatedBuildings.Contains(b.Id, StringComparer.OrdinalIgnoreCase))
                {
                    downstreamScore += 12.0;
                    res.IsRescueLink = true;
                    res.Pros.Insert(0, Loc.Pick(
                        "📜 直接达成进行中指令【" + oi.ZhName + "】指定建筑要求！",
                        "📜 Directly fulfills active order [" + oi.DisplayName + "] building target!"));
                }
                else if (b.Kind == "Institution" && b.ServedNeeds.Any(sn => oi.RelatedNeeds.Contains(sn.NeedId, StringComparer.OrdinalIgnoreCase)))
                {
                    downstreamScore += 8.0;
                    res.Pros.Add(Loc.Pick(
                        "📜 直接满足进行中指令【" + oi.ZhName + "】所需的【服务】条件！",
                        "📜 Directly fulfills active order [" + oi.DisplayName + "] service need!"));
                }
            }

            // Biome special mechanics & World Map Modifiers synergy
            if (!alreadyOwned && !hasFreeRuin)
                ApplyBiomeAndMapSynergyForBuilding(b, ctx, res, ref contextCrisis, ref synergyScore);

            // Construction cost warning
            if (b.ConstructionCosts.Count > 0)
            {
                int partsCost = b.ConstructionCosts.Where(c => c.GoodId == "[Mat Processed] Parts").Sum(c => c.Amount);
                int partsStock = ctx.GetStorage("[Mat Processed] Parts");
                if (partsCost > 0 && partsStock < partsCost && ctx.IsFromSave)
                    res.Warnings.Add(Loc.Pick(
                        "⚠️ 建造成本提示：需要零件×" + partsCost + "，当前库存仅 " + partsStock,
                        "⚠️ Build cost: needs Parts ×" + partsCost + " (stock: " + partsStock + ")"));
                else
                    synergyScore += 1.5;
            }

            upstreamScore = Math.Min(30.0, upstreamScore);
            downstreamScore = Math.Min(28.0, downstreamScore);
            if (!res.IsBrokenChain && !terrainBlocked && !alreadyOwned && !hasFreeRuin)
            {
                // Baseline adaptability score for healthy, usable buildings even without active crisis
                contextCrisis = Math.Max(contextCrisis, 6.0) + (contextCrisis > 0 ? 2.0 : 0.0);
                // Multi-usable-recipe versatility bonus
                int usableRecipes = res.RecipeDiags.Count(d => !d.IsBroken);
                if (usableRecipes >= 2) upstreamScore = Math.Min(30.0, upstreamScore + 4.0);
                if (b.Kind == "Workshop" && b.Recipes.Any(r => r.OutputGoodId.StartsWith("[Food Processed]")) && usableRecipes > 0)
                    downstreamScore = Math.Min(28.0, downstreamScore + 3.0);
                if (b.Kind == "Extractor" && upstreamScore > 0)
                {
                    downstreamScore = Math.Min(28.0, downstreamScore + 10.0);
                    scarcityScore = Math.Max(scarcityScore, 7.0);
                }
                if (b.Id == "Greenhouse Workshop" && upstreamScore > 0)
                {
                    downstreamScore = Math.Min(28.0, downstreamScore + 6.0);
                    scarcityScore = Math.Max(scarcityScore, 7.0);
                }
            }
            contextCrisis = Math.Min(18.0, contextCrisis);
            synergyScore = Math.Max(0.0, Math.Min(14.0, synergyScore));
            scarcityScore = Math.Min(10.0, scarcityScore);

            double rawTotal = upstreamScore + downstreamScore + contextCrisis + synergyScore + scarcityScore;
            if (alreadyOwned) rawTotal = Math.Min(rawTotal, 26.0);
            if (hasFreeRuin) rawTotal = Math.Min(rawTotal, 34.0);
            if (res.IsBrokenChain) rawTotal = Math.Min(rawTotal, 34.0);

            res.TotalScore = (int)Math.Round(Math.Max(0, Math.Min(100, rawTotal)));
            ApplyTier(res);
            res.Dimensions.Add(new DimensionScore { Name = Loc.Pick("上游/地形可行", "Upstream/Terrain"), Score = Math.Round(upstreamScore, 1), MaxScore = 30, ColorHex = res.IsBrokenChain ? "#E74C3C" : "#2ECC71" });
            res.Dimensions.Add(new DimensionScore { Name = Loc.Pick("下游/士气/救活", "Downstream/Resolve"), Score = Math.Round(downstreamScore, 1), MaxScore = 28, ColorHex = res.IsRescueLink ? "#F1C40F" : "#3498DB" });
            res.Dimensions.Add(new DimensionScore { Name = Loc.Pick("天气/事件/危机", "Weather/Events"), Score = Math.Round(contextCrisis, 1), MaxScore = 18, ColorHex = "#E67E22" });
            res.Dimensions.Add(new DimensionScore { Name = Loc.Pick("加成/专精/联动", "Synergy/Specs"), Score = Math.Round(synergyScore, 1), MaxScore = 14, ColorHex = "#E0B354" });
            res.Dimensions.Add(new DimensionScore { Name = Loc.Pick("稀缺度/星级", "Scarcity/Stars"), Score = Math.Round(scarcityScore, 1), MaxScore = 10, ColorHex = "#9B59B6" });
            return res;
        }

        private void ApplyBiomeAndMapSynergyForBuilding(
            BuildingInfo b,
            GameStateContext ctx,
            EvaluationResult res,
            ref double contextCrisis,
            ref double synergyScore)
        {
            if (b == null || ctx == null || res.IsBrokenChain) return;

            var allRecipes = new List<RecipeInfo>();
            allRecipes.AddRange(b.Recipes);
            allRecipes.AddRange(b.GatherRecipes);

            Func<string, int, bool> hasRecipeOutput = (goodId, minStars) =>
            {
                return allRecipes.Any(r => string.Equals(r.OutputGoodId, goodId, StringComparison.OrdinalIgnoreCase) && r.Stars >= minStars);
            };
            Func<string, bool> usesGoodInRecipe = goodId =>
            {
                return b.Recipes.Any(r => r.InputSlots.Any(sl => sl.Any(ga => string.Equals(ga.GoodId, goodId, StringComparison.OrdinalIgnoreCase))));
            };

            string biome = ctx.BiomeId ?? "";

            if (string.Equals(biome, "Royal Woodlands", StringComparison.OrdinalIgnoreCase))
            {
                bool woodHeavy = b.Kind == "Workshop" && b.Recipes.Any(r =>
                    r.Stars >= 2
                    && (r.OutputGoodId == "[Mat Processed] Planks" || r.OutputGoodId == "[Crafting] Coal" || r.OutputGoodId == "[Vessel] Pottery" || r.OutputGoodId == "[Food Processed] Jerky" || r.OutputGoodId == "[Needs] Incense")
                    && r.InputSlots.Any(sl => sl.Any(ga => ga.GoodId == "[Mat Raw] Wood")));
                if (woodHeavy)
                {
                    synergyScore += 2.5;
                    res.Pros.Add(Loc.Pick("🌲 契合【皇家林地·林地的礼物】：木材充沛，耗木高星产线原料无忧", "🌲 Fits [Royal Woodlands]: Abundant wood powers high-star recipes"));
                }
            }
            else if (string.Equals(biome, "Coral Forest", StringComparison.OrdinalIgnoreCase))
            {
                if (hasRecipeOutput("[Mat Processed] Planks", 2))
                {
                    contextCrisis += 4.0;
                    res.Pros.Add(Loc.Pick("🪸 契合【珊瑚森林】：树木掉多种副产但纯木偏少，高星木板大幅省木", "🪸 Fits [Coral Forest]: High-star Planks conserve scarce pure wood"));
                }
                bool highValProc = b.Kind == "Workshop" && b.Recipes.Any(r =>
                    r.Stars >= 2 && (r.OutputGoodId.StartsWith("[Food Processed]") || r.OutputGoodId.StartsWith("[Needs]")));
                if (highValProc)
                {
                    synergyScore += 2.5;
                    res.Pros.Add(Loc.Pick("🪸 契合【鼓舞人心的压力】：敌意提供的双倍暴击放大高价值加工收益", "🪸 Fits [Inspiring Pressure]: Hostility double-yield boosts refined goods"));
                }
            }
            else if (string.Equals(biome, "The Marshlands", StringComparison.OrdinalIgnoreCase))
            {
                if (b.Kind == "GathererHut" && b.GatherRecipes.Any(r => r.GradeLevel >= 2))
                {
                    contextCrisis += 6.0;
                    res.Pros.Add(Loc.Pick("🍄 契合【沼泽地·采集知识/巨型有机体】：采集加速且可开采禁地巨型无限节点！", "🍄 Fits [Marshlands]: Faster gathering & unlocks giant Forbidden nodes!"));
                }
            }
            else if (string.Equals(biome, "Moorlands", StringComparison.OrdinalIgnoreCase))
            {
                if (hasRecipeOutput("[Tools] Simple Tools", 1) || hasRecipeOutput("[Metal] Copper Bar", 1))
                {
                    contextCrisis += 4.5;
                    res.Pros.Add(Loc.Pick("🏺 契合【猩红果园·皇家考古学家】：为远古遗迹挖掘提供核心工具/金属支撑", "🏺 Fits [Scarlet Orchard]: Fuels archaeological digs with tools/metal"));
                }
            }
            else if (string.Equals(biome, "Cave", StringComparison.OrdinalIgnoreCase))
            {
                if (!ctx.IsTradeBlocked && (hasRecipeOutput("[Packs] Pack of Trade Goods", 1) || hasRecipeOutput("[Packs] Pack of Luxury Goods", 1)))
                {
                    contextCrisis += 5.5;
                    res.Pros.Add(Loc.Pick("💰 契合【乱石峡谷·资源中心区/黑市】：卖货加速商人到来，琥珀可直接在黑市采购！", "💰 Fits [Rocky Ravine]: Trade speeds traders & fuels the Black Market!"));
                }
                if (hasRecipeOutput("[Mat Processed] Planks", 2))
                {
                    contextCrisis += 3.5;
                    res.Pros.Add(Loc.Pick("🪨 【乱石峡谷】石树木材偏紧，高星木板显著省木", "🪨 [Rocky Ravine]: Scarce wood makes high-star Planks vital"));
                }
                if (b.Kind == "Mine" || b.Kind == "FishingHut")
                {
                    synergyScore += 3.0;
                    res.Pros.Add(Loc.Pick("🪨 契合【乱石峡谷】富矿多湖地形", "🪨 Fits [Rocky Ravine] ore- and lake-rich terrain"));
                }
            }
            else if (string.Equals(biome, "Bay", StringComparison.OrdinalIgnoreCase))
            {
                if (b.Kind == "FishingHut")
                {
                    contextCrisis += 6.0;
                    res.Pros.Add(Loc.Pick("⚓ 契合【沿海林地·深渊的礼物】：多湖泊地形，用鱼饵后可解锁火塘献祭水藻降敌意！", "⚓ Fits [Coastal Grove]: Bait unlocks Algae sacrifice to lower hostility!"));
                }
                if (hasRecipeOutput("[Packs] Pack of Crops", 1) || hasRecipeOutput("[Packs] Pack of Provisions", 1))
                {
                    contextCrisis += 4.0;
                    res.Pros.Add(Loc.Pick("⛵ 助力【水黾港】远征探险队补给以获取稀有蓝图", "⛵ Supplies Strider Port expeditions for rare blueprints"));
                }
            }
            else if (string.Equals(biome, "Wasteland", StringComparison.OrdinalIgnoreCase))
            {
                if (b.Kind == "Mine")
                {
                    contextCrisis += 7.0;
                    res.Pros.Add(Loc.Pick("⚒️ 契合【灰色矮树丛·基石熔炉】：开采矿脉储量可领【雷疫碎片】自主锻造基石！", "⚒️ Fits [Ashen Thicket]: Mining grants Thunderblight Shards for the Forge!"));
                }
                bool oreIndustry = b.Kind == "Workshop" && (
                    usesGoodInRecipe("[Metal] Copper Bar") || usesGoodInRecipe("[Metal] Crystalized Dew") || usesGoodInRecipe("[Crafting] Salt")
                    || hasRecipeOutput("[Metal] Copper Bar", 1) || hasRecipeOutput("[Metal] Crystalized Dew", 1) || hasRecipeOutput("[Crafting] Salt", 1));
                if (oreIndustry)
                {
                    synergyScore += 4.5;
                    res.Pros.Add(Loc.Pick("🤖 契合【皇家采矿业务】：制造消耗铜锭/晶露/盐可自动获赠雨朋克搬运车！", "🤖 Fits [Royal Mining Business]: Copper/Dew/Salt recipes grant free haulers!"));
                }
            }
            else if (string.Equals(biome, "Poro Biome", StringComparison.OrdinalIgnoreCase))
            {
                if (b.Kind == "RainCatcher" || b.Kind == "Extractor")
                {
                    contextCrisis += 5.0;
                    res.Pros.Add(Loc.Pick("💧 契合【竹林平原】：稳定供水喂养【巨型羽喙兽】产肥造沃土！", "💧 Fits [Bamboo Flats]: Supplies water to feed the Fluffbeak for fertilizer!"));
                }
                if (b.Kind == "Farm" && ctx.DiscoveredFertileSoilCount > 0)
                {
                    synergyScore += 5.0;
                    res.Pros.Add(Loc.Pick("🌱 契合【农夫的骄傲】：羽喙兽肥料持续提高农庄双倍产出率！", "🌱 Fits [Farmer's Pride]: Fertilizer stacks farm double-yield chance!"));
                }
            }
            else if (string.Equals(biome, "Sealed Biome", StringComparison.OrdinalIgnoreCase))
            {
                if (hasRecipeOutput("[Mat Processed] Planks", 2))
                {
                    contextCrisis += 5.5;
                    res.Pros.Add(Loc.Pick("🛡️ 契合【被封印的森林·深渊复仇】：每砍10棵树永久+2敌意，高星省木至关重要！", "🛡️ Fits [Sealed Forest]: Cutting trees spikes hostility; save wood!"));
                }
            }
            else if (string.Equals(biome, "Cursed Royal Woodlands", StringComparison.OrdinalIgnoreCase))
            {
                if (hasRecipeOutput("[Tools] Simple Tools", 1) || b.Kind == "Institution")
                {
                    contextCrisis += 4.0;
                    res.Pros.Add(Loc.Pick("👻 契合【被诅咒的皇家林地】：应对亡灵限时诉求与盲盒空地压力", "👻 Fits [Cursed Royal Woodlands]: Handles ghost quests & blind glades"));
                }
            }

            // World Map Modifiers
            if (ctx.IsSpringsBlocked && b.Kind == "RainCatcher")
            {
                contextCrisis += 6.0;
                res.Pros.Add(Loc.Pick("🏜️ 地图特性【旱地】无间歇泉：集雨器是本局唯一雨水来源！", "🏜️ Modifier [Barren Lands / Dry]: Rain Collector is your only rainwater source!"));
            }
            if (ctx.IsNoGladeHostility && (b.Kind == "GathererHut" || hasRecipeOutput("[Tools] Simple Tools", 1)))
            {
                contextCrisis += 4.5;
                res.Pros.Add(Loc.Pick("🔭 契合地图特性【瞭望塔】（开空地0敌意）：可积极开图采大点/开箱冲声望！", "🔭 Modifier [Watchtower] (0 glade hostility): Explore freely for nodes & caches!"));
            }
            if (ctx.MapModifierIds.Any(m => m.IndexOf("Ruins", StringComparison.OrdinalIgnoreCase) >= 0)
                && (hasRecipeOutput("[Mat Processed] Planks", 2) || hasRecipeOutput("[Mat Processed] Bricks", 2) || hasRecipeOutput("[Mat Processed] Fabric", 2)))
            {
                contextCrisis += 3.5;
                res.Pros.Add(Loc.Pick("🏚️ 契合地图特性【废墟】：高效建材便于直接修复空地免费废墟", "🏚️ Modifier [Ruins]: Efficient materials help rebuild free glade ruins"));
            }
            if (ctx.MapModifierIds.Any(m => m.IndexOf("Dangerous Lands", StringComparison.OrdinalIgnoreCase) >= 0
                    || m.IndexOf("Forbidden Lands", StringComparison.OrdinalIgnoreCase) >= 0
                    || m.IndexOf("Untamed Wilds", StringComparison.OrdinalIgnoreCase) >= 0)
                && (hasRecipeOutput("[Tools] Simple Tools", 1) || hasRecipeOutput("[Crafting] Coal", 1) || hasRecipeOutput("[Crafting] Oil", 1) || hasRecipeOutput("[Crafting] Sea Marrow", 1)))
            {
                contextCrisis += 4.0;
                res.Pros.Add(Loc.Pick("⚠️ 高危空地地图修正：工具与高效燃料便于快速解决高危/双威胁空地事件", "⚠️ High-danger glade modifier: Tools & fuel speed up tough glade events"));
            }
        }

        private void EvaluateOutputsDownstreamAndContext(
            BuildingInfo b,
            List<RecipeInfo> recipes,
            GameStateContext ctx,
            HashSet<string> unlocked,
            Dictionary<string, List<string>> brokenUpstreamMap,
            Dictionary<string, List<string>> mysteryNeedsMap,
            Dictionary<string, List<string>> eventMissingGoods,
            EvaluationResult res,
            ref double downstreamScore,
            ref double contextCrisis,
            ref double synergyScore,
            ref double scarcityScore)
        {
            double bestScarcity = 0;
            bool rescuedAny = false;
            var hitMysteries = new HashSet<string>();
            var hitEvents = new HashSet<string>();
            var hitOrderModels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var activeOrderIds = ctx.EffectiveActiveOrderIds();
            bool fuelCrisisAdded = false;
            bool foodCrisisAdded = false;

            foreach (var r in recipes)
            {
                if (string.IsNullOrEmpty(r.OutputGoodId)) continue;
                string gid = r.OutputGoodId;
                var diag = res.RecipeDiags.FirstOrDefault(d => d.RecipeId == r.Id);
                bool recipeUsable = diag == null || !diag.IsBroken;

                // Scarcity vs existing unlocked buildings
                int bestOwnedStar = -1;
                bool bestOwnedIsFallback = false;
                foreach (var bid in unlocked)
                {
                    BuildingInfo bi;
                    if (!_db.BuildingsById.TryGetValue(bid, out bi)) continue;
                    foreach (var er in bi.Recipes.Concat(bi.GatherRecipes))
                    {
                        if (string.Equals(er.OutputGoodId, gid, StringComparison.OrdinalIgnoreCase))
                        {
                            int s = bi.IsFallbackStarter() ? 0 : er.Stars;
                            if (s > bestOwnedStar) { bestOwnedStar = s; bestOwnedIsFallback = bi.IsFallbackStarter(); }
                        }
                    }
                }
                double scVal = (bestOwnedStar < 0) ? (r.Stars >= 3 ? 10 : (r.Stars == 2 ? 8 : 5))
                    : (bestOwnedIsFallback ? (r.Stars >= 3 ? 9.5 : (r.Stars == 2 ? 7.5 : 4))
                    : (r.Stars > bestOwnedStar ? 7 : 2));
                if (scVal > bestScarcity) bestScarcity = scVal;

                // 1. Reverse rescue unlocked broken building
                List<string> blockedBldgs;
                if (recipeUsable && brokenUpstreamMap.TryGetValue(gid, out blockedBldgs) && blockedBldgs.Count > 0)
                {
                    rescuedAny = true;
                    res.IsRescueLink = true;
                    downstreamScore += 14.0;
                    res.Pros.Insert(0, Loc.Pick(
                        "🔥 逆向救活：为已解锁的【" + string.Join("、", blockedBldgs.Take(3)) + "】补齐缺失原料【" + _db.GoodZh(gid) + "】！",
                        "🔥 Rescues Chain: Supplies missing [" + _db.GoodEn(gid) + "] for [" + string.Join(", ", blockedBldgs.Take(3)) + "]!"));
                }

                // 2. Dynamic Race Needs & Resolve/Storm/Threshold
                List<GameDatabase.RaceNeedRef> needRefs;
                if (_db.RaceNeedsByGood.TryGetValue(gid, out needRefs))
                {
                    foreach (var nr in needRefs)
                    {
                        RaceLiveState rls;
                        int pop = 0;
                        ctx.RacePopulation.TryGetValue(nr.Race.Id, out pop);
                        if (pop <= 0) continue;
                        ctx.RaceStates.TryGetValue(nr.Race.Id, out rls);
                        double mult = recipeUsable ? 1.0 : 0.25;

                        if (rls != null && (rls.ProjectedStormResolve <= 2.0 || rls.LeavingProgress > 0))
                        {
                            downstreamScore += 6.5 * mult;
                            if (recipeUsable)
                                res.Pros.Add(Loc.Pick(
                                    "🚨 稳士气救急：【" + nr.Race.ZhName + "】风暴预估士气 " + rls.ProjectedStormResolve.ToString("0.0") + "，【" + _db.GoodZh(gid) + "】(+" + nr.Need.ResolveBonus + ")可防出走！",
                                    "🚨 Resolve Rescue: [" + nr.Race.DisplayName + "] storm resolve " + rls.ProjectedStormResolve.ToString("0.0") + "; [" + _db.GoodEn(gid) + "] (+" + nr.Need.ResolveBonus + ") prevents leaving!"));
                        }
                        else if (rls != null && !ctx.IsResolveReputationLocked && rls.GapToRepThreshold > 0 && rls.GapToRepThreshold <= 8.5)
                        {
                            downstreamScore += 6.0 * mult;
                            if (recipeUsable)
                                res.Pros.Add(Loc.Pick(
                                    "🏆 冲声望窗口：【" + nr.Race.ZhName + "】距阈值差 " + rls.GapToRepThreshold.ToString("0.0") + "，【" + _db.GoodZh(gid) + "】(+" + nr.Need.ResolveBonus + ")助冲声望！",
                                    "🏆 Rep Push: [" + nr.Race.DisplayName + "] is " + rls.GapToRepThreshold.ToString("0.0") + " to threshold; [" + _db.GoodEn(gid) + "] (+" + nr.Need.ResolveBonus + ") helps push Rep!"));
                        }
                        else
                        {
                            downstreamScore += 3.8 * mult;
                            if (recipeUsable)
                                res.Pros.Add(Loc.Pick(
                                    "🟢 满足【" + nr.Race.ZhName + "】需求：" + _db.GoodZh(gid) + "(+" + nr.Need.ResolveBonus + "士气)",
                                    "🟢 Satisfies [" + nr.Race.DisplayName + "]: " + _db.GoodEn(gid) + " (+" + nr.Need.ResolveBonus + " Resolve)"));
                        }

                        if (rls != null && rls.ProhibitedGoods.Contains(gid))
                            res.Warnings.Add(Loc.Pick(
                                "🟡 消费禁令提示：当前已禁止【" + nr.Race.ZhName + "】消费" + _db.GoodZh(gid) + "，投产后记得放开",
                                "🟡 Consumption Ban: [" + nr.Race.DisplayName + "] forbidden from [" + _db.GoodEn(gid) + "]; re-enable when ready"));

                        // 3. Weather Mystery Defense Check!
                        if (recipeUsable && !string.IsNullOrEmpty(nr.Need.Category))
                        {
                            List<string> ms;
                            if (mysteryNeedsMap.TryGetValue(nr.Need.Category, out ms))
                            {
                                foreach (var mName in ms)
                                {
                                    if (hitMysteries.Add(mName + "|" + nr.Need.Category))
                                    {
                                        contextCrisis += 8.5;
                                        res.Pros.Add(Loc.Pick(
                                            "⛈️ 抵御风暴谜团【" + mName + "】：产出【" + _db.GoodZh(gid) + "】满足【" + nr.Need.CategoryZh + "】豁免惩罚！",
                                            "⛈️ Counters Storm Mystery [" + mName + "]: [" + _db.GoodEn(gid) + "] fills [" + nr.Need.DisplayCategory + "]!"));
                                    }
                                }
                            }
                        }
                    }
                }

                // 4. Active Glade Event Missing Goods Rescue!
                List<string> evNames;
                if (recipeUsable && eventMissingGoods.TryGetValue(gid, out evNames))
                {
                    foreach (var en in evNames.Take(2))
                    {
                        if (hitEvents.Add(en + "|" + gid))
                        {
                            contextCrisis += (en.Contains("[高危]") || en.Contains("[High Danger]")) ? 11.0 : 7.0;
                            res.Pros.Add(Loc.Pick(
                                "🚨 救急未解事件【" + en + "】：可生产所缺物资【" + _db.GoodZh(gid) + "】！",
                                "🚨 Event Rescue [" + en + "]: Produces needed [" + _db.GoodEn(gid) + "]!"));
                        }
                    }
                }

                // 5. Fuel & Food Macro Survival Crises
                GoodInfo gi;
                if (_db.GoodsById.TryGetValue(gid, out gi) && recipeUsable)
                {
                    if (!fuelCrisisAdded && (gid == "[Crafting] Coal" || gid == "[Crafting] Oil" || gid == "[Crafting] Sea Marrow"))
                    {
                        if (ctx.EstimatedFuelMinutes < 7.0 || (ctx.GetStorage("[Mat Raw] Wood") + ctx.GetStorage("[Crafting] Coal") < 20))
                        {
                            fuelCrisisAdded = true;
                            contextCrisis += 10.0;
                            res.Pros.Add(Loc.Pick(
                                "🔥 燃料危机救急：当前燃料仅够约 " + ctx.EstimatedFuelMinutes + " 分钟，急需高效燃料【" + gi.ZhName + "】！",
                                "🔥 Fuel Crisis: Only ~" + ctx.EstimatedFuelMinutes + " min left; [" + gi.DisplayName + "] is vital!"));
                        }
                        else if (ctx.BiomeId == "Sealed Biome" || ctx.BiomeId == "Cave" || ctx.BiomeId == "Coral Forest")
                        {
                            contextCrisis += 5.0;
                            res.Pros.Add(Loc.Pick(
                                "🗺️ 生态省木：【" + _db.BiomeZh(ctx.BiomeId) + "】产出替代燃料【" + gi.ZhName + "】收益显著",
                                "🗺️ Wood Saver: Alternate fuel [" + gi.DisplayName + "] shines in [" + _db.BiomeEn(ctx.BiomeId) + "]"));
                        }
                    }
                    if (!foodCrisisAdded && gi.Eatable && gi.Category == "Food Processed" && ctx.FoodPerCapita < 2.2)
                    {
                        foodCrisisAdded = true;
                        contextCrisis += 9.0;
                        res.Pros.Add(Loc.Pick(
                            "🍖 余粮不足救急：当前人均口粮仅 " + ctx.FoodPerCapita.ToString("0.0") + "，加工食品可倍增口粮续航！",
                            "🍖 Food Crisis: Only " + ctx.FoodPerCapita.ToString("0.0") + " per villager; complex food stretches supply!"));
                    }
                }

                // 6. Stacked Live +X Production Bonus Explosion!
                int rawBonus;
                if (recipeUsable && ctx.RawGoodsProductionBonus.TryGetValue(gid, out rawBonus) && rawBonus > 0)
                {
                    double bonusPts = Math.Min(9.0, 3.0 + rawBonus * 1.6);
                    synergyScore += bonusPts;
                    res.Pros.Add(Loc.Pick(
                        "⚡ 局内产量加成爆发：当前【" + _db.GoodZh(gid) + " +" + rawBonus + "】，单次产出直接暴涨！",
                        "⚡ Stacked Yield Bonus: [" + _db.GoodEn(gid) + " +" + rawBonus + "] multiplies output!"));
                }

                // 7. Essential Categories & Trade Locks
                if (gid == "[Mat Processed] Planks" || gid == "[Mat Processed] Bricks" || gid == "[Mat Processed] Fabric")
                {
                    if (bestOwnedStar <= 0 && recipeUsable)
                    {
                        downstreamScore += 7.0;
                        res.Pros.Add(Loc.Pick(
                            "🟢 升级基础建材【" + _db.GoodZh(gid) + "】产线（大幅省料提速）",
                            "🟢 Upgrades core material [" + _db.GoodEn(gid) + "] (saves inputs & time)"));
                    }
                }
                else if (gid == "[Tools] Simple Tools" && recipeUsable)
                {
                    downstreamScore += ctx.IsResolveReputationLocked ? 12.0 : 8.0;
                    res.Pros.Add(Loc.Pick(
                        "🟢 核心声望工具【简易工具】" + (ctx.IsResolveReputationLocked ? "（士气声望已封锁，开箱更关键！）" : "（可开空地宝箱冲声望）"),
                        "🟢 Key Rep item [Simple Tools]" + (ctx.IsResolveReputationLocked ? " (Resolve Rep locked — caches are vital!)" : " (opens glade caches for Rep)")));
                }
                else if ((gid == "[Vessel] Barrels" || gid == "[Vessel] Pottery" || gid == "[Vessel] Waterskins") && recipeUsable)
                {
                    downstreamScore += 4.5;
                }
                else if (gid == "[Packs] Pack of Trade Goods" || gid == "[Packs] Pack of Luxury Goods")
                {
                    if (ctx.IsTradeBlocked)
                    {
                        synergyScore -= 6.0;
                        res.Warnings.Add(Loc.Pick("🔴 贸易封锁警告：本局贸易路线/商人已锁定，贸易礼包价值大幅下降！", "🔴 Trade Blocked: Trade routes/traders locked; pack value drops sharply!"));
                    }
                    else if (ctx.IsTradeSlowed)
                    {
                        synergyScore -= 2.5;
                        res.Warnings.Add(Loc.Pick("🟡 本局贸易速度受限/减速，礼包变现变慢", "🟡 Trading is slowed on this map"));
                    }
                    else if (recipeUsable) downstreamScore += 4.0;
                }

                // 8. Active uncompleted orders (includes auto-picked orders!)
                foreach (var oid in activeOrderIds)
                {
                    if (hitOrderModels.Contains(oid)) continue;
                    OrderInfo oi;
                    if (_db.OrdersById.TryGetValue(oid, out oi) && oi.RelatedGoods.Contains(gid, StringComparer.OrdinalIgnoreCase))
                    {
                        hitOrderModels.Add(oid);
                        downstreamScore += 6.0;
                        res.Pros.Add(Loc.Pick(
                            "📜 助力进行中指令【" + oi.ZhName + "】所需【" + _db.GoodZh(gid) + "】",
                            "📜 Supports active order [" + oi.DisplayName + "] needing [" + _db.GoodEn(gid) + "]"));
                    }
                }
            }

            if (recipes.Count > 0 && bestScarcity <= 2.0 && !rescuedAny)
                res.Warnings.Add(Loc.Pick("⚪ 职能重叠：该建筑的主要产出你已有同级或更高星级的替代建筑", "⚪ Overlap: You already have equal or higher-star producers for these goods"));
            scarcityScore = Math.Min(10.0, bestScarcity);
        }

        public EvaluationResult EvaluateEffect(string effectId, GameStateContext ctx)
        {
            EffectInfo eff;
            if (!_db.EffectsById.TryGetValue(effectId, out eff))
                return new EvaluationResult { ItemType = "Effect", ItemId = effectId, Title = effectId, TotalScore = 0, Tier = "D", TierColorHex = "#E74C3C" };

            if (eff.Cls == "BuildingEffectModel" && eff.RelatedBuildings.Count > 0)
                return EvaluateBuilding(eff.RelatedBuildings[0], ctx);

            var res = new EvaluationResult
            {
                ItemType = "Effect",
                ItemId = eff.Id,
                Title = eff.DisplayName,
                Subtitle = Loc.IsEn
                    ? ((eff.Rarity >= 2 ? "Cornerstone" : "Perk") + (eff.BuyValue > 0 ? " · Trader ~" + eff.BuyValue : ""))
                    : (eff.EnName + (eff.BuyValue > 0 ? " · 商人价参考 " + eff.BuyValue : ""))
            };
            res.TagSummary = eff.DisplayDesc;

            var unlocked = ctx.EffectiveUnlockedBuildings();
            var memo = new Dictionary<string, GoodAvailability>(StringComparer.OrdinalIgnoreCase);
            var brokenMap = FindCurrentlyBrokenUnlockedNeeds(ctx, memo);
            var eventMissing = GetActiveEventMissingGoods(ctx);
            bool hasStormThreat = ctx.SeasonalMysteries.Any(m => !m.IsPositive && (m.Status == "CurrentlyActive" || m.Status == "WillTriggerInStorm" || m.Status == "NearTrigger"));

            double synergy = 22.0;   // 0..38
            double chainBonus = 0.0; // 0..22
            double contextFit = 10.0;// 0..25
            double riskAdjust = 10.0;// 0..15

            foreach (var bid in eff.RelatedBuildings)
            {
                if (unlocked.Contains(bid))
                {
                    synergy += 18.0;
                    res.Pros.Add(Loc.Pick("🟢 直接强化已解锁建筑【" + _db.BuildingZh(bid) + "】！", "🟢 Directly boosts unlocked [" + _db.BuildingEn(bid) + "]!"));
                }
                else
                {
                    riskAdjust -= 6.0;
                    res.Warnings.Add(Loc.Pick("🟡 关联建筑【" + _db.BuildingZh(bid) + "】尚未解锁，当前无法立刻生效", "🟡 Target building [" + _db.BuildingEn(bid) + "] not unlocked yet"));
                }
            }

            foreach (var rid in eff.RelatedRaces)
            {
                int pop;
                if (ctx.RacePopulation.TryGetValue(rid, out pop) && pop > 0)
                {
                    synergy += 15.0;
                    res.Pros.Add(Loc.Pick("🟢 直接强化本局种族【" + _db.RaceZh(rid) + "】(" + pop + "人)", "🟢 Directly boosts active species [" + _db.RaceEn(rid) + "] (" + pop + ")"));
                }
                else
                {
                    riskAdjust -= 8.0;
                    res.Warnings.Add(Loc.Pick("🔴 关联种族【" + _db.RaceZh(rid) + "】不在本局！", "🔴 Target species [" + _db.RaceEn(rid) + "] not present!"));
                }
            }

            foreach (var gid in eff.RelatedGoods)
            {
                var av = EvaluateGoodAvailability(gid, ctx, 0, null, memo);
                if (av.Score >= 0.75)
                {
                    synergy += 11.0;
                    res.Pros.Add(Loc.Pick("🟢 关联物资【" + _db.GoodZh(gid) + "】当前产线成熟(" + av.Reason + ")", "🟢 Linked good [" + _db.GoodEn(gid) + "] is ready (" + av.Reason + ")"));
                }
                else if (brokenMap.ContainsKey(gid))
                {
                    chainBonus += 16.0;
                    res.IsRescueLink = true;
                    res.Pros.Add(Loc.Pick("🔥 可缓解已解锁建筑【" + string.Join("、", brokenMap[gid].Take(2)) + "】缺【" + _db.GoodZh(gid) + "】", "🔥 Helps fix [" + string.Join(", ", brokenMap[gid].Take(2)) + "] missing [" + _db.GoodEn(gid) + "]"));
                }
                else if (eventMissing.ContainsKey(gid))
                {
                    chainBonus += 14.0;
                    res.Pros.Add(Loc.Pick("🚨 缓解未解空地事件【" + eventMissing[gid][0] + "】所缺【" + _db.GoodZh(gid) + "】", "🚨 Supplies [" + _db.GoodEn(gid) + "] for event [" + eventMissing[gid][0] + "]"));
                }
                else if (av.Score == 0.0)
                {
                    riskAdjust -= 5.0;
                    res.Warnings.Add(Loc.Pick("🟡 关联物资【" + _db.GoodZh(gid) + "】目前无产线无库存", "🟡 Linked good [" + _db.GoodEn(gid) + "] has no supply or stock"));
                }
            }

            string d = eff.DescZh ?? "";
            if (d.Contains("敌意") && (d.Contains("降低") || d.Contains("减少") || d.Contains("-")))
            {
                double b = (ctx.HostilityLevel >= 3 || hasStormThreat) ? 22.0 : 14.0;
                contextFit += b;
                res.Pros.Add(hasStormThreat
                    ? Loc.Pick("⛈️ 敌意降低可压制当前即将/正在触发的负面风暴谜团！", "⛈️ Lower hostility suppresses active/upcoming Storm Mysteries!")
                    : Loc.Pick("🟢 降敌意属于全阶段顶配属性", "🟢 Hostility reduction is top-tier in all stages"));
            }
            if (d.Contains("急躁") && (d.Contains("降低") || d.Contains("减慢")))
            {
                contextFit += ctx.Impatience >= 6 ? 18.0 : 10.0;
                res.Pros.Add(Loc.Pick("🟢 缓解女王急躁度压力", "🟢 Relieves Queen's Impatience pressure"));
            }
            if (d.Contains("燃料") && (ctx.EstimatedFuelMinutes < 7.0 || ctx.BiomeId != "Royal Woodlands"))
            {
                contextFit += ctx.EstimatedFuelMinutes < 7.0 ? 18.0 : 10.0;
                res.Pros.Add(Loc.Pick("🔥 当前燃料续航约 " + ctx.EstimatedFuelMinutes + " 分钟，燃料增益收益极高", "🔥 Fuel lasts ~" + ctx.EstimatedFuelMinutes + " min; fuel bonus is high value"));
            }
            if (d.Contains("贸易") || d.Contains("琥珀"))
            {
                if (ctx.IsTradeBlocked)
                {
                    synergy -= 20.0;
                    res.Warnings.Add(Loc.Pick("🔴 贸易封锁警告：本局贸易已锁定，贸易类基石几乎空转！", "🔴 Trade Blocked: Trade perks are mostly dead on this map!"));
                }
                else if (ctx.IsTradeSlowed)
                {
                    synergy -= 8.0;
                    res.Warnings.Add(Loc.Pick("🟡 本局贸易减速，贸易收益打折", "🟡 Trading is slowed on this map"));
                }
                else
                {
                    contextFit += 10.0;
                    res.Pros.Add(Loc.Pick("🟢 贸易/琥珀经济滚雪球效应显著", "🟢 Strong trade/Amber snowball economy"));
                }
            }
            if (d.Contains("士气") && (d.Contains("+") || d.Contains("提升") || d.Contains("增加")))
            {
                contextFit += ctx.IsResolveReputationLocked ? 5.0 : 12.0;
                res.Pros.Add(Loc.Pick(
                    "🟢 士气加成有助于风暴抗压" + (ctx.IsResolveReputationLocked ? "（注：士气冲声望已锁）" : "与后期冲声望"),
                    "🟢 Resolve bonus helps weather Storms" + (ctx.IsResolveReputationLocked ? " (note: Resolve Rep locked)" : " & push Rep")));
            }
            if ((d.Contains("孢子") || d.Contains("腐化")) && (ctx.IsBlightActive || ctx.TotalActiveCysts > 0))
            {
                contextFit += 12.0;
                res.Pros.Add(Loc.Pick("🦠 对抗当前枯萎病腐化危机", "🦠 Counters active Blightrot corruption"));
            }
            if (!eff.IsPositive)
            {
                synergy = Math.Max(0, synergy - 28);
                res.Warnings.Add(Loc.Pick("⚠️ 该效果包含负面代价，请权衡承受能力", "⚠️ Contains a negative tradeoff; weigh carefully"));
            }

            // World Map Modifier locks
            if (ctx.IsOrdersBlocked && (d.Contains("完成指令") || d.Contains("个指令") || d.Contains("限时指令") || d.Contains("交付指令")))
            {
                synergy -= 22.0;
                res.Warnings.Add(Loc.Pick("🔴 地图特性已禁用女王指令：该基石在本局无法触发！", "🔴 Orders Disabled by map modifier: cannot trigger!"));
            }
            if (ctx.GrassAmountRatio <= 0.01 && (d.Contains("肥沃土壤") || d.Contains("农田") || eff.RelatedBuildings.Any(rb => rb.IndexOf("Farm", StringComparison.OrdinalIgnoreCase) >= 0)))
            {
                synergy -= 18.0;
                res.Warnings.Add(Loc.Pick("🔴 地图无肥沃土壤：农耕类基石极难生效！", "🔴 No Fertile Soil on map: farming perks barely work!"));
            }

            // Biome synergies for Cornerstones & Perks
            if (string.Equals(ctx.BiomeId, "Cave", StringComparison.OrdinalIgnoreCase) && !ctx.IsTradeBlocked && (d.Contains("贸易") || d.Contains("琥珀")))
            {
                contextFit += 6.0;
                res.Pros.Add(Loc.Pick("💰 契合【乱石峡谷·资源中心区/黑市】：贸易与琥珀收益大幅放大", "💰 Fits [Rocky Ravine]: Trade & Amber shine with the Black Market"));
            }
            if (string.Equals(ctx.BiomeId, "Wasteland", StringComparison.OrdinalIgnoreCase) && (d.Contains("矿") || d.Contains("铜") || d.Contains("盐") || d.Contains("晶露")))
            {
                contextFit += 6.0;
                res.Pros.Add(Loc.Pick("⚒️ 契合【灰色矮树丛】：联动采矿雷疫碎片与自动搬运车", "⚒️ Fits [Ashen Thicket]: Synergizes with mining shards & haulers"));
            }
            if (string.Equals(ctx.BiomeId, "The Marshlands", StringComparison.OrdinalIgnoreCase) && (d.Contains("采集") || d.Contains("营地")))
            {
                contextFit += 6.0;
                res.Pros.Add(Loc.Pick("🍄 契合【沼泽地】：叠加采集营地与巨型节点收益", "🍄 Fits [Marshlands]: Stacks with camps & giant nodes"));
            }
            if (string.Equals(ctx.BiomeId, "Sealed Biome", StringComparison.OrdinalIgnoreCase) && (d.Contains("木材") || d.Contains("木板") || d.Contains("树木")))
            {
                contextFit += 6.5;
                res.Pros.Add(Loc.Pick("🛡️ 契合【被封印的森林·深渊复仇】：省木少砍树严控敌意", "🛡️ Fits [Sealed Forest]: Saves wood to restrain hostility"));
            }
            if (string.Equals(ctx.BiomeId, "Coral Forest", StringComparison.OrdinalIgnoreCase) && (d.Contains("双倍") || d.Contains("额外")))
            {
                contextFit += 4.5;
                res.Pros.Add(Loc.Pick("🪸 契合【珊瑚森林】：与生态双倍暴击叠加", "🪸 Fits [Coral Forest]: Stacks with biome double-yield"));
            }

            // Active Queen's Orders synergy
            var activeOrderIds = ctx.EffectiveActiveOrderIds();
            if (eff.RelatedGoods.Any(g => activeOrderIds.Any(oid => _db.OrdersById.ContainsKey(oid) && _db.OrdersById[oid].RelatedGoods.Contains(g, StringComparer.OrdinalIgnoreCase))))
            {
                chainBonus += 8.0;
                res.Pros.Add(Loc.Pick("📜 产线增益直接助力进行中女王指令！", "📜 Production bonus directly helps an active order!"));
            }

            synergy = Math.Max(0.0, Math.Min(38.0, synergy));
            chainBonus = Math.Min(22.0, chainBonus);
            contextFit = Math.Min(25.0, contextFit);
            riskAdjust = Math.Max(0.0, Math.Min(15.0, riskAdjust));

            res.TotalScore = (int)Math.Round(Math.Max(0, Math.Min(100, synergy + chainBonus + contextFit + riskAdjust)));
            ApplyTier(res);
            res.Dimensions.Add(new DimensionScore { Name = Loc.Pick("产线/种族契合", "Chain/Species Fit"), Score = Math.Round(synergy, 1), MaxScore = 38, ColorHex = "#2ECC71" });
            res.Dimensions.Add(new DimensionScore { Name = Loc.Pick("断链/事件补救", "Chain/Event Rescue"), Score = Math.Round(chainBonus, 1), MaxScore = 22, ColorHex = "#F1C40F" });
            res.Dimensions.Add(new DimensionScore { Name = Loc.Pick("天气/敌意/环境", "Weather/Hostility"), Score = Math.Round(contextFit, 1), MaxScore = 25, ColorHex = "#E67E22" });
            res.Dimensions.Add(new DimensionScore { Name = Loc.Pick("生效稳定性", "Reliability"), Score = Math.Round(riskAdjust, 1), MaxScore = 15, ColorHex = "#E0B354" });
            return res;
        }

        public EvaluationResult EvaluateOrder(string orderModelId, List<string> rewards, GameStateContext ctx)
        {
            OrderInfo oi;
            if (!_db.OrdersById.TryGetValue(orderModelId, out oi))
                return new EvaluationResult { ItemType = "Order", ItemId = orderModelId, Title = orderModelId, TotalScore = 0, Tier = "D", TierColorHex = "#E74C3C" };

            double mins = Math.Round(oi.TimeToFail / 60.0, 1);
            var res = new EvaluationResult
            {
                ItemType = "Order",
                ItemId = oi.Id,
                Title = oi.DisplayName,
                Subtitle = oi.CanBeFailed
                    ? Loc.Pick("⏱️ 限时指令(" + mins + "分钟)", "⏱️ Timed Order (" + mins + " min)")
                    : Loc.Pick("常规指令", "Standard Order")
            };
            res.TagSummary = string.IsNullOrEmpty(oi.DisplayDesc)
                ? Loc.Pick("根据条件完成即可获得声望与下方奖励", "Complete objectives to earn Reputation and rewards below")
                : oi.DisplayDesc;

            var unlocked = ctx.EffectiveUnlockedBuildings();
            var memo = new Dictionary<string, GoodAvailability>(StringComparer.OrdinalIgnoreCase);

            double feasibility = 40.0;
            double rewardVal = 15.0;

            foreach (var rid in oi.RelatedRaces)
            {
                int pop;
                if (ctx.RacePopulation.TryGetValue(rid, out pop) && pop > 0)
                    res.Pros.Add(Loc.Pick("🟢 关联种族【" + _db.RaceZh(rid) + "】在场(" + pop + "人)", "🟢 Required species [" + _db.RaceEn(rid) + "] present (" + pop + ")"));
                else
                {
                    feasibility -= 15.0;
                    res.Warnings.Add(Loc.Pick("🔴 关联种族【" + _db.RaceZh(rid) + "】不在本局！", "🔴 Required species [" + _db.RaceEn(rid) + "] not present!"));
                }
            }
            foreach (var bid in oi.RelatedBuildings)
            {
                if (unlocked.Contains(bid))
                    res.Pros.Add(Loc.Pick("🟢 关联建筑【" + _db.BuildingZh(bid) + "】已解锁", "🟢 Required building [" + _db.BuildingEn(bid) + "] unlocked"));
                else
                {
                    feasibility -= oi.CanBeFailed ? 22.0 : 8.0;
                    res.Warnings.Add(Loc.Pick("🟡 需要【" + _db.BuildingZh(bid) + "】但尚未解锁", "🟡 Needs [" + _db.BuildingEn(bid) + "] (not unlocked yet)"));
                }
            }
            foreach (var gid in oi.RelatedGoods)
            {
                var av = EvaluateGoodAvailability(gid, ctx, 0, null, memo);
                if (av.Score >= 0.75) res.Pros.Add(Loc.Pick("🟢 所需物资【" + _db.GoodZh(gid) + "】已可稳定自产", "🟢 Needed good [" + _db.GoodEn(gid) + "] readily produced"));
                else if (av.Score >= 0.40) res.Pros.Add(Loc.Pick("🟡 所需物资【" + _db.GoodZh(gid) + "】可用库存或保底满足", "🟡 Needed good [" + _db.GoodEn(gid) + "] via stock/starter"));
                else
                {
                    feasibility -= oi.CanBeFailed ? 16.0 : 7.0;
                    res.Warnings.Add(Loc.Pick("🔴 所需物资【" + _db.GoodZh(gid) + "】暂无稳定来源", "🔴 Needed good [" + _db.GoodEn(gid) + "] has no steady source"));
                }
            }
            if (oi.CanBeFailed)
            {
                res.Warnings.Add(Loc.Pick("⏱️ 注意：此为限时指令，接取前请确认人手与材料准备就绪！", "⏱️ Timed Order: Confirm labor & materials before accepting!"));
                if (feasibility < 32.0) feasibility -= 8.0;
            }
            if (ctx.IsTradeBlocked && (oi.Id.ToLower().Contains("trade") || oi.ZhName.Contains("贸易")))
            {
                feasibility -= 25.0;
                res.Warnings.Add(Loc.Pick("🔴 本局贸易已封锁，贸易类指令极难完成！", "🔴 Trade Blocked: Trade orders are nearly impossible!"));
            }

            string od = (oi.CustomDescZh ?? "") + " " + (oi.ZhName ?? "");
            bool isGladeOrder = od.Contains("森林空地") || od.Contains("空地") || oi.Id.IndexOf("Glade", StringComparison.OrdinalIgnoreCase) >= 0;
            if (isGladeOrder && ctx.IsNoGladeHostility)
            {
                feasibility += 8.0;
                res.Pros.Add(Loc.Pick("🔭 契合地图特性【瞭望塔】：开空地不加敌意，开图指令收益极高！", "🔭 Modifier [Watchtower]: 0 glade hostility makes exploration orders easy!"));
            }
            else if (isGladeOrder && string.Equals(ctx.BiomeId, "Sealed Biome", StringComparison.OrdinalIgnoreCase))
            {
                feasibility -= 4.0;
                res.Warnings.Add(Loc.Pick("🟡 【被封印的森林】提示：砍树开空地会永久增加敌意，注意控制砍伐量", "🟡 [Sealed Forest]: Cutting trees permanently raises hostility"));
            }
            if (string.Equals(ctx.BiomeId, "Cave", StringComparison.OrdinalIgnoreCase) && !ctx.IsTradeBlocked
                && (od.Contains("贸易") || od.Contains("琥珀") || oi.Id.IndexOf("Trade", StringComparison.OrdinalIgnoreCase) >= 0 || oi.Id.IndexOf("Amber", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                feasibility += 6.0;
                res.Pros.Add(Loc.Pick("💰 契合【乱石峡谷·资源中心区】：贸易流转快，易于达成！", "💰 Fits [Rocky Ravine]: Fast trade flow makes this easy!"));
            }
            if (string.Equals(ctx.BiomeId, "Bay", StringComparison.OrdinalIgnoreCase) && rewards != null && rewards.Any(rw => rw.Contains("Blueprint")))
            {
                rewardVal += 5.0;
                res.Pros.Add(Loc.Pick("⚓ 【沿海林地】声望给蓝图较少，指令奖励蓝图格外珍贵！", "⚓ [Coastal Grove]: Blueprint rewards are extra valuable here!"));
            }
            if (ctx.IsPauseBlocked && oi.CanBeFailed)
            {
                feasibility -= 8.0;
                res.Warnings.Add(Loc.Pick("⚠️ 本局地图修正禁止暂停，接取限时指令需留足余量！", "⚠️ Pause disabled by modifier; leave extra margin for timed orders!"));
            }

            if (rewards != null && rewards.Count > 0)
            {
                foreach (var rw in rewards)
                {
                    if (rw.Contains("Blueprint"))
                    {
                        string bn = rw.Replace(" Blueprint", "").Trim();
                        if (_db.BuildingsById.ContainsKey(bn))
                        {
                            var bEval = EvaluateBuilding(bn, ctx);
                            rewardVal += bEval.TotalScore * 0.22;
                            res.Pros.Add(Loc.Pick(
                                "🎁 奖励蓝图【" + bEval.Title + "】(评分 " + bEval.TotalScore + " / " + bEval.Tier + "级)",
                                "🎁 Reward Blueprint [" + bEval.Title + "] (Score " + bEval.TotalScore + " / " + bEval.Tier + ")"));
                        }
                        else { rewardVal += 10.0; res.Pros.Add(Loc.Pick("🎁 奖励蓝图：", "🎁 Reward Blueprint: ") + rw); }
                    }
                    else if (_db.EffectsById.ContainsKey(rw))
                    {
                        var eEval = EvaluateEffect(rw, ctx);
                        rewardVal += eEval.TotalScore * 0.18;
                        res.Pros.Add(Loc.Pick(
                            "🎁 奖励特权【" + eEval.Title + "】(评分 " + eEval.TotalScore + ")",
                            "🎁 Reward Perk [" + eEval.Title + "] (Score " + eEval.TotalScore + ")"));
                    }
                    else if (rw.Contains("Parts")) { rewardVal += 10.0; res.Pros.Add(Loc.Pick("🎁 稀缺奖励：", "🎁 Rare Reward: ") + rw); }
                    else rewardVal += 4.0;
                }
            }

            feasibility = Math.Max(0, Math.Min(55, feasibility));
            rewardVal = Math.Max(0, Math.Min(45, rewardVal));
            res.TotalScore = (int)Math.Round(feasibility + rewardVal);
            ApplyTier(res);
            res.Dimensions.Add(new DimensionScore { Name = Loc.Pick("完成可行性", "Feasibility"), Score = Math.Round(feasibility, 1), MaxScore = 55, ColorHex = "#2ECC71" });
            res.Dimensions.Add(new DimensionScore { Name = Loc.Pick("奖励综合价值", "Reward Value"), Score = Math.Round(rewardVal, 1), MaxScore = 45, ColorHex = "#E0B354" });
            return res;
        }

        public List<HealthReportItem> BuildHealthReport(GameStateContext ctx)
        {
            var items = new List<HealthReportItem>();
            var unlocked = ctx.EffectiveUnlockedBuildings();
            var memo = new Dictionary<string, GoodAvailability>(StringComparer.OrdinalIgnoreCase);

            // 1. Unlocked broken workshops
            foreach (var bid in unlocked)
            {
                BuildingInfo b;
                if (!_db.BuildingsById.TryGetValue(bid, out b) || b.IsFallbackStarter() || b.Kind != "Workshop") continue;
                foreach (var r in b.Recipes)
                {
                    var missingSlots = new List<string>();
                    var suggest = new List<string>();
                    foreach (var slot in r.InputSlots)
                    {
                        double best = 0;
                        foreach (var ga in slot)
                        {
                            var av = EvaluateGoodAvailability(ga.GoodId, ctx, 0, null, memo);
                            if (av.Score > best) best = av.Score;
                        }
                        if (best < 0.36)
                        {
                            missingSlots.Add(string.Join("/", slot.Select(x => _db.GoodName(x.GoodId)).Take(3)));
                            foreach (var ga in slot)
                            {
                                List<GameDatabase.ProducerRef> ps;
                                if (_db.ProducersByGood.TryGetValue(ga.GoodId, out ps))
                                {
                                    foreach (var p in ps.Where(x => !x.Building.IsFallbackStarter()).Take(2))
                                        if (!suggest.Contains(p.Building.Id)) suggest.Add(p.Building.Id);
                                }
                            }
                        }
                    }
                    if (missingSlots.Count > 0)
                    {
                        items.Add(new HealthReportItem
                        {
                            Category = Loc.Pick("断链工坊", "Broken Workshops"),
                            Severity = "High",
                            Title = Loc.Pick(
                                "【" + b.ZhName + "】的 " + _db.GoodZh(r.OutputGoodId) + GameDatabase.StarsStr(r.Stars) + " 断链",
                                "[" + b.DisplayName + "] " + _db.GoodEn(r.OutputGoodId) + " " + GameDatabase.StarsStr(r.Stars) + " broken"),
                            Detail = Loc.Pick("缺少上游原料：", "Missing upstream inputs: ") + string.Join("; ", missingSlots),
                            SuggestedBuildingIds = suggest.Take(4).ToList()
                        });
                    }
                }
            }

            // 2. Unmet race needs
            foreach (var kv in ctx.RacePopulation)
            {
                if (kv.Value <= 0) continue;
                RaceInfo ri;
                if (!_db.RacesById.TryGetValue(kv.Key, out ri)) continue;
                foreach (var nd in ri.Needs)
                {
                    if (nd.IsHouseBased || string.IsNullOrEmpty(nd.GoodId)) continue;
                    var av = EvaluateGoodAvailability(nd.GoodId, ctx, 0, null, memo);
                    if (av.Score < 0.45)
                    {
                        var suggest = new List<string>();
                        List<GameDatabase.ProducerRef> ps;
                        if (_db.ProducersByGood.TryGetValue(nd.GoodId, out ps))
                        {
                            foreach (var p in ps.Where(x => !x.Building.IsFallbackStarter()).Take(3))
                                if (!suggest.Contains(p.Building.Id)) suggest.Add(p.Building.Id);
                        }
                        items.Add(new HealthReportItem
                        {
                            Category = Loc.Pick("种族缺口", "Unmet Needs"),
                            Severity = nd.RequiresInstitution ? "Info" : "Medium",
                            Title = Loc.Pick(
                                ri.ZhName + " 缺少【" + nd.ZhName + "】(+" + nd.ResolveBonus + "士气)",
                                ri.DisplayName + " missing [" + nd.DisplayName + "] (+" + nd.ResolveBonus + " Resolve)"),
                            Detail = (nd.RequiresInstitution ? Loc.Pick("需搭配对应服务建筑；", "Needs matching service building; ") : "")
                                + Loc.Pick("当前获取状态：", "Status: ") + av.Reason,
                            SuggestedBuildingIds = suggest
                        });
                    }
                }
            }

            // 3. Unexploited discovered map resources
            foreach (var kv in ctx.DiscoveredDeposits)
            {
                MapNodeInfo node;
                if (!_db.DepositsById.TryGetValue(kv.Key, out node) || kv.Value.Count <= 0) continue;
                int maxGrade = -1;
                foreach (var bid in unlocked)
                {
                    BuildingInfo bi;
                    if (!_db.BuildingsById.TryGetValue(bid, out bi) || bi.Kind != "GathererHut") continue;
                    foreach (var gr in bi.GatherRecipes)
                        if (string.Equals(gr.OutputGoodId, node.MainGood, StringComparison.OrdinalIgnoreCase))
                            maxGrade = Math.Max(maxGrade, gr.GradeLevel);
                }
                if (maxGrade < node.MinGradeLevel)
                {
                    var suggest = _db.Buildings
                        .Where(b => b.Kind == "GathererHut" && b.GatherRecipes.Any(gr => string.Equals(gr.OutputGoodId, node.MainGood, StringComparison.OrdinalIgnoreCase) && gr.GradeLevel >= node.MinGradeLevel))
                        .Select(b => b.Id).ToList();
                    items.Add(new HealthReportItem
                    {
                        Category = Loc.Pick("未开采资源", "Unexploited Resources"),
                        Severity = node.SizeType == 1 ? "High" : "Medium",
                        Title = Loc.Pick(
                            kv.Value.Count + " 处" + (node.SizeType == 1 ? "大型" : "小型") + _db.GoodZh(node.MainGood) + "节点尚未充分利用",
                            kv.Value.Count + (node.SizeType == 1 ? " Large " : " Small ") + _db.GoodEn(node.MainGood) + " node(s) unexploited"),
                        Detail = maxGrade >= 0
                            ? Loc.Pick("现有营地星级不足，无法开采大型节点", "Current camp grade too low for large nodes")
                            : Loc.Pick("尚未解锁对应采集营地", "Matching gatherer camp not unlocked"),
                        SuggestedBuildingIds = suggest
                    });
                }
            }
            if (ctx.DiscoveredFertileSoilCount >= 6)
            {
                bool hasFarm = unlocked.Any(u => { BuildingInfo bi; return _db.BuildingsById.TryGetValue(u, out bi) && bi.Kind == "Farm"; });
                if (!hasFarm)
                {
                    items.Add(new HealthReportItem
                    {
                        Category = Loc.Pick("未开采资源", "Unexploited Resources"),
                        Severity = "High",
                        Title = Loc.Pick(
                            "已探明 " + ctx.DiscoveredFertileSoilCount + " 格肥沃土壤，但尚无农场",
                            ctx.DiscoveredFertileSoilCount + " fertile soil tiles discovered, no farm unlocked"),
                        Detail = Loc.Pick(
                            "可优先考虑小农场、种植园或草药园以建立稳定种植线",
                            "Consider Small Farm, Plantation, or Herb Garden for steady crops"),
                        SuggestedBuildingIds = new List<string> { "SmallFarm", "Plantation", "Herb Garden" }
                    });
                }
            }

            return items;
        }

        private static void ApplyTier(EvaluationResult res)
        {
            if (res.TotalScore >= 82) { res.Tier = "S"; res.TierColorHex = "#E0B354"; }
            else if (res.TotalScore >= 68) { res.Tier = "A"; res.TierColorHex = "#2ECC71"; }
            else if (res.TotalScore >= 52) { res.Tier = "B"; res.TierColorHex = "#3498DB"; }
            else if (res.TotalScore >= 36) { res.Tier = "C"; res.TierColorHex = "#F39C12"; }
            else { res.Tier = "D"; res.TierColorHex = "#E74C3C"; }
        }
    }
}
