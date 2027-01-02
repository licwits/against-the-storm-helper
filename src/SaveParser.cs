using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace AtsHelper
{
    public static class SaveParser
    {
        public static string DefaultSaveDir
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    @"AppData\LocalLow\Eremite Games\Against the Storm");
            }
        }

        public static string DefaultSavePath
        {
            get { return Path.Combine(DefaultSaveDir, "Save.save"); }
        }

        public static string DefaultMetaSavePath
        {
            get { return Path.Combine(DefaultSaveDir, "MetaSave.save"); }
        }

        private static string ReadFileWithRetry(string path, int retries)
        {
            Exception lastEx = null;
            for (int i = 0; i < retries; i++)
            {
                try
                {
                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var sr = new StreamReader(fs, Encoding.UTF8))
                    {
                        return sr.ReadToEnd();
                    }
                }
                catch (Exception ex)
                {
                    lastEx = ex;
                    Thread.Sleep(150);
                }
            }
            throw lastEx ?? new IOException(Loc.Pick("无法读取存档文件: ", "Failed to read save file: ") + path);
        }

        private static long CoordKey(int x, int y)
        {
            return ((long)x << 32) | (uint)y;
        }

        public static GameStateContext ParseSave(string savePath, GameDatabase db)
        {
            string raw = ReadFileWithRetry(savePath, 4);
            var ser = new JavaScriptSerializer();
            ser.MaxJsonLength = int.MaxValue;
            ser.RecursionLimit = 128;
            var root = ser.Deserialize<Dictionary<string, object>>(raw);

            var ctx = new GameStateContext();
            ctx.IsFromSave = true;
            ctx.IsSimulated = false;
            ctx.SavePath = savePath;
            ctx.SyncTime = File.GetLastWriteTime(savePath);
            ctx.GameVersion = GameDatabase.GetStr(root, "version");

            // Conditions
            var cond = GameDatabase.GetDict(root, "conditions");
            if (cond != null)
            {
                ctx.BiomeId = GameDatabase.GetStr(cond, "biomeName");
                ctx.Difficulty = GameDatabase.GetStr(cond, "difficulty");
                ctx.ReputationToWin = GameDatabase.GetDouble(cond, "reputationToWin");
                if (ctx.ReputationToWin <= 0) ctx.ReputationToWin = 14;
                ctx.ImpatienceToLose = GameDatabase.GetDouble(cond, "reputationPenaltyToLoose");
                if (ctx.ImpatienceToLose <= 0) ctx.ImpatienceToLose = 14;
                if (GameDatabase.GetBool(cond, "isBlightActive")) ctx.IsBlightActive = true;
                foreach (var mid in GameDatabase.GetStrList(cond, "earlyEffects"))
                    AddUniqueModifier(ctx, mid);
                foreach (var mid in GameDatabase.GetStrList(cond, "lateEffects"))
                    AddUniqueModifier(ctx, mid);
            }

            // Blight activation override
            var blightAct = GameDatabase.GetDict(root, "blightActivation");
            if (blightAct != null && GameDatabase.GetBool(blightAct, "active"))
                ctx.IsBlightActive = true;

            // Gameplay
            var gp = GameDatabase.GetDict(root, "gameplay");
            if (gp != null)
            {
                ctx.Year = Math.Max(1, GameDatabase.GetInt(gp, "year"));
                ctx.Season = GameDatabase.GetInt(gp, "season");
            }

            // GameObjectives
            var obj = GameDatabase.GetDict(root, "gameObjectives");
            if (obj != null)
            {
                ctx.Reputation = GameDatabase.GetDouble(obj, "reputation");
                ctx.Impatience = GameDatabase.GetDouble(obj, "reputationPenalty");
            }

            // Hostility
            var host = GameDatabase.GetDict(root, "hostility");
            if (host != null)
            {
                ctx.HostilityLevel = GameDatabase.GetInt(host, "level");
                ctx.HostilityPoints = GameDatabase.GetInt(host, "points");
            }

            // Content (unlocked blueprints, replaced blueprints)
            var content = GameDatabase.GetDict(root, "content");
            if (content != null)
            {
                foreach (var b in GameDatabase.GetStrList(content, "buildings"))
                    ctx.UnlockedBuildings.Add(b);
                foreach (var b in GameDatabase.GetStrList(content, "replacedBuildings"))
                    ctx.ReplacedBuildings.Add(b);
            }

            // Active Effects & Locks (must parse before RaceLiveState threshold calc!)
            var effState = GameDatabase.GetDict(root, "effects");
            if (effState != null)
            {
                ReadIntDict(effState, "rawGoodsProductionBonus", ctx.RawGoodsProductionBonus);
                ReadDoubleDict(effState, "buildingPercentageProductionBonus", ctx.BuildingProductionBonus);
                ReadDoubleDict(effState, "buildingPercentageExtraProductionBonus", ctx.BuildingExtraProdBonus);
                ReadDoubleDict(effState, "buildingPercentageProductionRateBonus", ctx.BuildingSpeedBonus);
                ReadDoubleDict(effState, "recipesTagsProductionRateBonus", ctx.RecipeTagSpeedBonus);
                ReadIntDict(effState, "bonusRacesReputationTreshold", ctx.RaceThresholdBonus);

                var rsvBonusDict = GameDatabase.GetDict(effState, "resolveEffectsBonusResolve");
                if (rsvBonusDict != null && rsvBonusDict.ContainsKey("Comfortable Job"))
                {
                    try { ctx.ComfortableJobBonusResolve = 5 + Convert.ToInt32(rsvBonusDict["Comfortable Job"]); } catch { }
                }

                ctx.GlobalProductionRateBonus = GameDatabase.GetDouble(effState, "globalProductionRateBonus");
                double fuelRate = GameDatabase.GetDouble(effState, "fuelConsumptionSpeed");
                ctx.FuelConsumptionRate = fuelRate > 0 ? fuelRate : 1.0;
                double trRate = GameDatabase.GetDouble(effState, "tradersIntervalRate");
                ctx.TraderIntervalRate = trRate > 0 ? trRate : 1.0;
                ctx.NegativeMysteryMinHostilityShift = GameDatabase.GetInt(effState, "negativeSeasonalEffectsMinHostilityChange");
                ctx.GlobalThresholdBonus = GameDatabase.GetInt(effState, "bonusGlobalReputationTresholdIncrease");

                ctx.IsTradeBlocked = GetListCount(effState, "traderLocks") > 0 || GetListCount(effState, "routesLocks") > 0;
                ctx.IsResolveReputationLocked = GetListCount(effState, "reputationFromResolveLocks") > 0;
                ctx.IsFavoringLocked = GetListCount(effState, "favoringLocks") > 0;
                ctx.IsConsumptionControlLocked = GetListCount(effState, "consumptionControlLocks") > 0;
                ctx.IsHearthSacrificeLocked = GetListCount(effState, "hearthSacrificeBlockOwners") > 0;
                ctx.IsOrdersBlocked = GetListCount(effState, "ordersLocks") > 0;
                ctx.IsSpringsBlocked = GetListCount(effState, "springsLocks") > 0;
                ctx.IsPauseBlocked = GetListCount(effState, "pauseBlockOwners") > 0;
                ctx.IsGladeInfoBlocked = GetListCount(effState, "dangerousGladeInfoBlocksOwners") > 0;

                if (effState.ContainsKey("grassAmountRatio"))
                {
                    try { ctx.GrassAmountRatio = Convert.ToDouble(effState["grassAmountRatio"]); } catch { ctx.GrassAmountRatio = 1.0; }
                }

                foreach (var bgId in GameDatabase.GetStrList(effState, "backgroundEffects"))
                {
                    if (bgId.StartsWith("[Map Mod]", StringComparison.OrdinalIgnoreCase))
                        AddUniqueModifier(ctx, bgId);
                }

                foreach (var gd in GameDatabase.GetDictList(effState, "goodsPerMin"))
                {
                    string gm = GameDatabase.GetStr(gd, "model");
                    if (!string.IsNullOrEmpty(gm) && db.EffectsById.ContainsKey(gm))
                        ctx.ActiveCornerstones.Add(gm);
                }
            }

            // Hooked active effects (catches trader/event perks & map modifiers not in cornerstones.activeCornerstones)
            var hooked = GameDatabase.GetDict(root, "hookedEffects");
            if (hooked != null)
            {
                object aeObj;
                if (hooked.TryGetValue("activeEffects", out aeObj) && aeObj is ArrayList)
                {
                    foreach (var item in (ArrayList)aeObj)
                    {
                        string hId = null;
                        if (item is string)
                            hId = (string)item;
                        else
                        {
                            var hd = item as Dictionary<string, object>;
                            if (hd != null) hId = GameDatabase.GetStr(hd, "model");
                        }
                        if (string.IsNullOrEmpty(hId)) continue;

                        if (hId.StartsWith("[Map Mod]", StringComparison.OrdinalIgnoreCase)
                            || hId.StartsWith("ModifierEffect_", StringComparison.OrdinalIgnoreCase))
                        {
                            AddUniqueModifier(ctx, hId);
                        }
                        else if (db.EffectsById.ContainsKey(hId)
                            && !hId.StartsWith("[BIOME]", StringComparison.OrdinalIgnoreCase)
                            && !hId.StartsWith("[Need]", StringComparison.OrdinalIgnoreCase))
                        {
                            ctx.ActiveCornerstones.Add(hId);
                        }
                    }
                }
            }

            ctx.IsNoGladeHostility = false;
            foreach (var mid in ctx.MapModifierIds)
            {
                if (mid.IndexOf("No Hostility", StringComparison.OrdinalIgnoreCase) >= 0
                    && mid.IndexOf("Year", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    ctx.IsNoGladeHostility = true;
                    break;
                }
            }

            // Cornerstones & pending picks
            var cs = GameDatabase.GetDict(root, "cornerstones");
            if (cs != null)
            {
                foreach (var a in GameDatabase.GetStrList(cs, "activeCornerstones"))
                    ctx.ActiveCornerstones.Add(a);
                object cpObj;
                if (cs.TryGetValue("currentPicks", out cpObj) && cpObj is ArrayList)
                    ExtractCornerstonePicks((ArrayList)cpObj, ctx.PendingCornerstoneOptions);
            }
            ctx.IsTradeSlowed = ctx.TraderIntervalRate < 0.75
                || ctx.ActiveCornerstones.Contains("Trade Block for Production Speed");

            // Prefs (allowed fuels)
            var prefs = GameDatabase.GetDict(root, "prefs");
            if (prefs != null)
            {
                var af = GameDatabase.GetDict(prefs, "allowedFuels");
                if (af != null)
                {
                    foreach (var kv in af)
                    {
                        try { if (Convert.ToBoolean(kv.Value)) ctx.AllowedFuels.Add(kv.Key); } catch { }
                    }
                }
            }

            // Actors (races population, resolve, target, leaving, rep gained, consumption permits, favorite)
            var actors = GameDatabase.GetDict(root, "actors");
            if (actors != null)
            {
                ctx.FavoriteRace = GameDatabase.GetStr(actors, "favoriteRace");
                object villsRaw;
                if (actors.TryGetValue("villagers", out villsRaw) && villsRaw != null)
                {
                    IEnumerable villItems = null;
                    if (villsRaw is Dictionary<string, object>)
                        villItems = ((Dictionary<string, object>)villsRaw).Values;
                    else if (villsRaw is ArrayList)
                        villItems = (ArrayList)villsRaw;

                    if (villItems != null)
                    {
                        foreach (var item in villItems)
                        {
                            var vd = item as Dictionary<string, object>;
                            if (vd == null) continue;
                            string race = GameDatabase.GetStr(vd, "race");
                            if (!string.IsNullOrEmpty(race))
                            {
                                int cur;
                                ctx.RacePopulation[race] = ctx.RacePopulation.TryGetValue(race, out cur) ? cur + 1 : 1;
                            }
                        }
                    }
                }

                var resolveDict = GameDatabase.GetDict(actors, "currentRacesResolve");
                if (resolveDict != null)
                {
                    foreach (var kv in resolveDict)
                    {
                        try { ctx.RaceResolve[kv.Key] = Convert.ToDouble(kv.Value); } catch { }
                        if (!ctx.RacePopulation.ContainsKey(kv.Key)) ctx.RacePopulation[kv.Key] = 0;
                    }
                }

                var targetDict = GameDatabase.GetDict(actors, "targetRacesResolve");
                var leavingDict = GameDatabase.GetDict(actors, "leavingProgress");
                var repGainDict = GameDatabase.GetDict(actors, "racesReputationGains");
                var permitsDict = GameDatabase.GetDict(actors, "consumptionPermits");

                foreach (var raceId in ctx.RacePopulation.Keys)
                {
                    var rs = new RaceLiveState();
                    rs.RaceId = raceId;
                    rs.Population = ctx.RacePopulation[raceId];
                    rs.CurrentResolve = ctx.RaceResolve.ContainsKey(raceId) ? ctx.RaceResolve[raceId] : 0;
                    rs.TargetResolve = GetDictDouble(targetDict, raceId, rs.CurrentResolve);
                    rs.LeavingProgress = GetDictDouble(leavingDict, raceId, 0);
                    rs.ReputationGained = GetDictDouble(repGainDict, raceId, 0);
                    rs.IsFavored = string.Equals(ctx.FavoriteRace, raceId, StringComparison.OrdinalIgnoreCase);

                    RaceInfo ri;
                    if (db.RacesById.TryGetValue(raceId, out ri))
                    {
                        int rb = ctx.RaceThresholdBonus.ContainsKey(raceId) ? ctx.RaceThresholdBonus[raceId] : 0;
                        double thr = ri.ResolveThresholdStart
                            + Math.Floor(rs.ReputationGained) * ri.ThresholdIncrease
                            + ctx.GlobalThresholdBonus + rb;
                        rs.NextRepThreshold = Math.Min(ri.ResolveThresholdMax, Math.Max(1.0, thr));
                    }
                    else
                    {
                        rs.NextRepThreshold = 30.0;
                    }

                    // Storm hostility resolve penalty formula: 4 + 2 * hostilityLevel (when not already in Storm)
                    double stormPenalty = 4.0 + 2.0 * Math.Max(0, ctx.HostilityLevel);
                    rs.ProjectedStormResolve = (ctx.Season == 2) ? rs.TargetResolve : (rs.TargetResolve - stormPenalty);

                    if (permitsDict != null && permitsDict.ContainsKey(raceId))
                    {
                        var rPerm = permitsDict[raceId] as Dictionary<string, object>;
                        if (rPerm != null)
                        {
                            foreach (var pkv in rPerm)
                            {
                                try { if (!Convert.ToBoolean(pkv.Value)) rs.ProhibitedGoods.Add(pkv.Key); } catch { }
                            }
                        }
                    }
                    ctx.RaceStates[raceId] = rs;
                }
            }
            if (ctx.RacePopulation.Count == 0 && content != null)
            {
                foreach (var r in GameDatabase.GetStrList(content, "races"))
                    ctx.RacePopulation[r] = 5;
            }

            // Built buildings, active cysts, hearths burning time, active relics/ruins
            double hearthBurnSecLeft = 0.0;
            int totalCysts = 0;
            var bldgs = GameDatabase.GetDict(root, "buildings");
            if (bldgs != null)
            {
                string[] keys = { "workshops", "camps", "gathererHuts", "farms", "mines", "fishingHuts", "rainCatchers", "institutions", "houses", "hearths", "storages", "blightPosts" };
                foreach (var k in keys)
                {
                    foreach (var bd in GameDatabase.GetDictList(bldgs, k))
                    {
                        string model = GameDatabase.GetStr(bd, "model");
                        if (!string.IsNullOrEmpty(model))
                        {
                            int cur;
                            ctx.BuiltBuildings[model] = ctx.BuiltBuildings.TryGetValue(model, out cur) ? cur + 1 : 1;
                        }
                        if (k == "hearths")
                        {
                            ctx.BuiltHearthsCount = Math.Max(ctx.BuiltHearthsCount, GameDatabase.GetDictList(bldgs, "hearths").Count);
                            hearthBurnSecLeft += GameDatabase.GetDouble(bd, "burningTimeLeft");
                        }
                        if (k == "blightPosts" || model == "Blight Post")
                            ctx.BuiltBlightPosts++;
                        var blight = GameDatabase.GetDict(bd, "blight");
                        if (blight != null)
                            totalCysts += GameDatabase.GetInt(blight, "activeCysts");
                    }
                }
                ctx.TotalActiveCysts = totalCysts;
                ctx.BuiltFarmfieldsCount = GameDatabase.GetDictList(bldgs, "farmfields").Count;

                // Active Relics (Glade events / Caches / Ruins)
                foreach (var rd in GameDatabase.GetDictList(bldgs, "relics"))
                {
                    bool finished = GameDatabase.GetBool(rd, "investigationFinished");
                    if (finished) continue;
                    string model = GameDatabase.GetStr(rd, "model");
                    if (string.IsNullOrEmpty(model)) continue;

                    var ar = new ActiveRelicState
                    {
                        Id = GameDatabase.GetInt(rd, "id"),
                        ModelId = model,
                        InvestigationStarted = GameDatabase.GetBool(rd, "investigationStarted"),
                        InvestigationFinished = false,
                        WorkProgress = GameDatabase.GetDouble(rd, "workProgress"),
                        DecisionIndex = GameDatabase.GetInt(rd, "decisionIndex")
                    };
                    object rsObj;
                    if (rd.TryGetValue("rewardsSets", out rsObj) && rsObj is ArrayList)
                    {
                        foreach (var setObj in (ArrayList)rsObj)
                        {
                            if (setObj is ArrayList)
                            {
                                var rList = new List<string>();
                                foreach (var rItem in (ArrayList)setObj)
                                    if (rItem != null) rList.Add(rItem.ToString());
                                ar.RewardSets.Add(rList);
                            }
                        }
                    }
                    ctx.ActiveRelics.Add(ar);

                    RelicInfo ri;
                    if (db.RelicsById.TryGetValue(model, out ri) && !string.IsNullOrEmpty(ri.RuinBuildingId))
                    {
                        ctx.DiscoveredRuinedBuildings.Add(ri.RuinBuildingId);
                    }
                }
            }

            // Goods storage + survival metrics (fuel minutes, food per capita, purging fire)
            var goodsOuter = GameDatabase.GetDict(root, "goods");
            if (goodsOuter != null)
            {
                foreach (var kv in GameDatabase.GetDictList(goodsOuter, "goods"))
                {
                    string key = GameDatabase.GetStr(kv, "Key");
                    int val = GameDatabase.GetInt(kv, "Value");
                    if (!string.IsNullOrEmpty(key))
                        ctx.StorageGoods[key] = val;
                }
            }

            double totalFuelSec = hearthBurnSecLeft;
            int totalFood = 0;
            foreach (var kv in ctx.StorageGoods)
            {
                if (kv.Value <= 0) continue;
                GoodInfo gi;
                if (db.GoodsById.TryGetValue(kv.Key, out gi))
                {
                    if (gi.Eatable) totalFood += kv.Value;
                    if (gi.CanBeBurned && gi.BurningTime > 0)
                    {
                        bool fuelAllowed = ctx.AllowedFuels.Count == 0 || ctx.AllowedFuels.Contains(gi.Id);
                        if (fuelAllowed) totalFuelSec += kv.Value * gi.BurningTime;
                    }
                }
            }
            ctx.TotalFoodUnits = totalFood;
            ctx.FoodPerCapita = ctx.TotalPopulation > 0 ? (totalFood / (double)ctx.TotalPopulation) : 99.0;
            double hearthDrainPerMin = Math.Max(1, ctx.BuiltHearthsCount) * Math.Max(0.25, ctx.FuelConsumptionRate) * 60.0;
            ctx.EstimatedFuelMinutes = Math.Round(totalFuelSec / hearthDrainPerMin, 1);
            ctx.PurgingFireStock = ctx.GetStorage("Blight Fuel") + ctx.GetStorage("[Mat Processed] Blight Fuel");

            // Seasonal Effects / Weather Mysteries
            var seDict = GameDatabase.GetDict(root, "seasonalEffects");
            if (seDict != null)
            {
                var effMap = GameDatabase.GetDict(seDict, "effects");
                if (effMap != null)
                {
                    foreach (var kv in effMap)
                    {
                        var ed = kv.Value as Dictionary<string, object>;
                        if (ed == null) continue;
                        string mId = GameDatabase.GetStr(ed, "model");
                        if (string.IsNullOrEmpty(mId)) mId = kv.Key;
                        int season = GameDatabase.GetInt(ed, "season");
                        int minH = GameDatabase.GetInt(ed, "minHostility");
                        bool isPos = GameDatabase.GetBool(ed, "isPositive");
                        bool isAct = GameDatabase.GetBool(ed, "isActive");
                        int stacks = GameDatabase.GetInt(ed, "stacks");
                        int effMinH = isPos ? minH : Math.Max(0, minH + ctx.NegativeMysteryMinHostilityShift);

                        string status;
                        if (isPos)
                            status = isAct ? "CurrentlyActive" : "DrizzleBuff";
                        else if (isAct && ctx.Season == 2)
                            status = "CurrentlyActive";
                        else if (ctx.HostilityLevel >= effMinH)
                            status = "WillTriggerInStorm";
                        else if (ctx.HostilityLevel == effMinH - 1)
                            status = "NearTrigger";
                        else
                            status = "Safe";

                        ctx.SeasonalMysteries.Add(new ActiveSeasonalMystery
                        {
                            ModelId = mId,
                            Season = season,
                            EffectiveMinHostility = effMinH,
                            IsPositive = isPos,
                            IsCurrentlyActive = isAct,
                            Stacks = stacks,
                            Status = status
                        });
                    }
                }
            }

            // World (with strict fog-of-war filtering!)
            var world = GameDatabase.GetDict(root, "world");
            if (world != null)
            {
                var undiscoveredTiles = new HashSet<long>();
                var glades = GameDatabase.GetDictList(world, "glades");
                ctx.TotalGlades = glades.Count;
                int discCount = 0;
                foreach (var g in glades)
                {
                    if (GameDatabase.GetBool(g, "wasDiscovered"))
                    {
                        discCount++;
                    }
                    else
                    {
                        foreach (var f in GameDatabase.GetDictList(g, "fields"))
                            undiscoveredTiles.Add(CoordKey(GameDatabase.GetInt(f, "x"), GameDatabase.GetInt(f, "y")));
                    }
                }
                ctx.DiscoveredGlades = discCount;

                var fieldsDict = GameDatabase.GetDict(world, "fields");
                if (fieldsDict != null)
                {
                    int fertileCount = 0;
                    foreach (var fd in GameDatabase.GetDictList(fieldsDict, "objects"))
                    {
                        if (GameDatabase.GetInt(fd, "type") == 40)
                        {
                            var pos = GameDatabase.GetDict(fd, "position");
                            if (pos != null)
                            {
                                long ck = CoordKey(GameDatabase.GetInt(pos, "x"), GameDatabase.GetInt(pos, "y"));
                                if (!undiscoveredTiles.Contains(ck)) fertileCount++;
                            }
                        }
                    }
                    ctx.DiscoveredFertileSoilCount = fertileCount;
                }

                AddDiscoveredNodes(world, "resourcesDeposits", undiscoveredTiles, ctx.DiscoveredDeposits, true);
                AddDiscoveredNodes(world, "lakes", undiscoveredTiles, ctx.DiscoveredLakes, false);
                AddDiscoveredNodes(world, "ore", undiscoveredTiles, ctx.DiscoveredOres, false);
                AddDiscoveredNodes(world, "springs", undiscoveredTiles, ctx.DiscoveredSprings, false);

                foreach (var item in GameDatabase.GetDictList(world, "naturalResources"))
                {
                    var val = GameDatabase.GetDict(item, "Value");
                    if (val == null || !GameDatabase.GetBool(val, "isActive")) continue;
                    string model = GameDatabase.GetStr(val, "model");
                    if (!string.IsNullOrEmpty(model))
                    {
                        int cur;
                        ctx.TreeCounts[model] = ctx.TreeCounts.TryGetValue(model, out cur) ? cur + 1 : 1;
                    }
                }
            }

            // Pending Blueprint picks
            var rr = GameDatabase.GetDict(root, "reputationRewards");
            if (rr != null)
            {
                object cpObj;
                if (rr.TryGetValue("currentPick", out cpObj) && cpObj != null)
                    ExtractStringOptions(cpObj, ctx.PendingBlueprintOptions, new[] { "options", "buildings", "picks", "model", "building" });
            }

            // Orders (picked & unpicked choices)
            var ordersDict = GameDatabase.GetDict(root, "orders");
            if (ordersDict != null)
            {
                foreach (var od in GameDatabase.GetDictList(ordersDict, "currentOrders"))
                {
                    var entry = new ActiveOrderEntry();
                    entry.OrderId = GameDatabase.GetInt(od, "id");
                    entry.ModelId = GameDatabase.GetStr(od, "model");
                    entry.Tier = GameDatabase.GetStr(od, "tierModel");
                    entry.Picked = GameDatabase.GetBool(od, "picked");
                    entry.Completed = GameDatabase.GetBool(od, "completed");
                    entry.Failed = GameDatabase.GetBool(od, "isFailed");
                    entry.TimeLeft = GameDatabase.GetDouble(od, "timeLeft");
                    entry.Rewards = GameDatabase.GetStrList(od, "rewards");
                    foreach (var pk in GameDatabase.GetDictList(od, "picks"))
                    {
                        entry.Picks.Add(new OrderPickOption
                        {
                            ModelId = GameDatabase.GetStr(pk, "model"),
                            Rewards = GameDatabase.GetStrList(pk, "rewards")
                        });
                    }
                    ctx.Orders.Add(entry);
                }
            }

            // Visiting Trader
            var trade = GameDatabase.GetDict(root, "trade");
            if (trade != null)
            {
                var visit = GameDatabase.GetDict(trade, "visit");
                if (visit != null)
                {
                    string tName = GameDatabase.GetStr(visit, "trader");
                    double prog = GameDatabase.GetDouble(visit, "travelProgress");
                    if (!string.IsNullOrEmpty(tName))
                    {
                        var tv = new TraderVisitInfo();
                        tv.TraderName = tName;
                        tv.IsArrived = (prog >= 0.99);
                        foreach (var gd in GameDatabase.GetDictList(visit, "goods"))
                        {
                            string gn = GameDatabase.GetStr(gd, "name");
                            int ga = GameDatabase.GetInt(gd, "amount");
                            if (!string.IsNullOrEmpty(gn) && ga > 0) tv.GoodsStock[gn] = ga;
                        }
                        foreach (var ed in GameDatabase.GetDictList(visit, "offeredEffects"))
                        {
                            tv.OfferedEffects.Add(new TraderOfferEffect
                            {
                                EffectId = GameDatabase.GetStr(ed, "effect"),
                                Sold = GameDatabase.GetBool(ed, "sold"),
                                Discounted = GameDatabase.GetBool(ed, "discounted"),
                                PriceRatio = GameDatabase.GetDouble(ed, "priceRatio")
                            });
                        }
                        ctx.VisitingTrader = tv;
                    }
                }
            }

            return ctx;
        }

        private static void AddUniqueModifier(GameStateContext ctx, string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            for (int i = 0; i < ctx.MapModifierIds.Count; i++)
            {
                if (string.Equals(ctx.MapModifierIds[i], id, StringComparison.OrdinalIgnoreCase))
                    return;
            }
            ctx.MapModifierIds.Add(id);
        }

        private static void ReadIntDict(Dictionary<string, object> parent, string key, Dictionary<string, int> target)
        {
            var d = GameDatabase.GetDict(parent, key);
            if (d == null) return;
            foreach (var kv in d)
            {
                try { target[kv.Key] = Convert.ToInt32(kv.Value); } catch { }
            }
        }

        private static void ReadDoubleDict(Dictionary<string, object> parent, string key, Dictionary<string, double> target)
        {
            var d = GameDatabase.GetDict(parent, key);
            if (d == null) return;
            foreach (var kv in d)
            {
                try { target[kv.Key] = Convert.ToDouble(kv.Value); } catch { }
            }
        }

        private static int GetListCount(Dictionary<string, object> parent, string key)
        {
            object v;
            if (parent.TryGetValue(key, out v) && v is ArrayList)
                return ((ArrayList)v).Count;
            return 0;
        }

        private static double GetDictDouble(Dictionary<string, object> d, string key, double fallback)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null)
            {
                try { return Convert.ToDouble(v); } catch { }
            }
            return fallback;
        }

        private static void AddDiscoveredNodes(
            Dictionary<string, object> world,
            string arrayKey,
            HashSet<long> undiscoveredTiles,
            Dictionary<string, DiscoveredNodeSummary> target,
            bool requireActive)
        {
            foreach (var item in GameDatabase.GetDictList(world, arrayKey))
            {
                var val = GameDatabase.GetDict(item, "Value");
                if (val == null) continue;
                if (requireActive && val.ContainsKey("isActive") && !GameDatabase.GetBool(val, "isActive"))
                    continue;
                if (val.ContainsKey("hasAnyCharges") && !GameDatabase.GetBool(val, "hasAnyCharges"))
                    continue;

                var pos = GameDatabase.GetDict(val, "position") ?? GameDatabase.GetDict(val, "field") ?? GameDatabase.GetDict(item, "Key");
                if (pos == null) continue;
                long ck = CoordKey(GameDatabase.GetInt(pos, "x"), GameDatabase.GetInt(pos, "y"));
                if (undiscoveredTiles.Contains(ck)) continue;

                string model = GameDatabase.GetStr(val, "model");
                if (string.IsNullOrEmpty(model)) model = GameDatabase.GetStr(val, "name");
                if (string.IsNullOrEmpty(model)) continue;

                int charges = GameDatabase.GetInt(val, "chargesLeft");
                if (charges == 0 && val.ContainsKey("charges")) charges = GameDatabase.GetInt(val, "charges");

                DiscoveredNodeSummary sum;
                if (!target.TryGetValue(model, out sum))
                {
                    sum = new DiscoveredNodeSummary { ModelId = model, Count = 0, TotalCharges = 0 };
                    target[model] = sum;
                }
                sum.Count++;
                sum.TotalCharges += charges;
            }
        }

        private static void ExtractCornerstonePicks(ArrayList list, List<string> outOpts)
        {
            foreach (var item in list)
            {
                if (item is string)
                {
                    string s = (string)item;
                    if (!string.IsNullOrEmpty(s) && !outOpts.Contains(s)) outOpts.Add(s);
                }
                else
                {
                    ExtractStringOptions(item, outOpts, new[] { "options", "effects", "model", "effect", "name" });
                }
            }
        }

        private static void ExtractStringOptions(object node, List<string> outOpts, string[] keys)
        {
            if (node == null) return;
            if (node is string)
            {
                string s = (string)node;
                if (!string.IsNullOrEmpty(s) && !outOpts.Contains(s)) outOpts.Add(s);
                return;
            }
            var dict = node as Dictionary<string, object>;
            if (dict != null)
            {
                foreach (var k in keys)
                {
                    object v;
                    if (dict.TryGetValue(k, out v) && v != null)
                    {
                        if (v is string)
                        {
                            string s = (string)v;
                            if (!string.IsNullOrEmpty(s) && !outOpts.Contains(s)) outOpts.Add(s);
                        }
                        else if (v is ArrayList)
                        {
                            foreach (var elem in (ArrayList)v)
                                ExtractStringOptions(elem, outOpts, keys);
                        }
                    }
                }
                return;
            }
            var arr = node as ArrayList;
            if (arr != null)
            {
                foreach (var elem in arr)
                    ExtractStringOptions(elem, outOpts, keys);
            }
        }
    }
}
