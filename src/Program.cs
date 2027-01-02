using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;

namespace AtsHelper
{
    public static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        public static int Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch { }
            string exePath = Assembly.GetExecutingAssembly().Location;
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string dbPath = Path.Combine(baseDir, "data", "game_db.json");
            if (!File.Exists(dbPath))
            {
                string parentTry = Path.GetFullPath(Path.Combine(baseDir, "..", "data", "game_db.json"));
                if (File.Exists(parentTry)) dbPath = parentTry;
            }

            if (args != null)
            {
                if (args.Contains("--self-test"))
                    return RunSelfTest(dbPath, Path.Combine(baseDir, "self_test_report.txt"), exePath);
                if (args.Contains("--daemon"))
                    return LifecycleManager.RunDaemonLoop(exePath);
                if (args.Contains("--install-autostart"))
                {
                    LifecycleManager.SetAutoStart(true, exePath);
                    return 0;
                }
                if (args.Contains("--uninstall-autostart"))
                {
                    LifecycleManager.SetAutoStart(false, exePath);
                    return 0;
                }
            }

            bool autoLaunched = args != null && args.Contains("--auto-launched");

            bool createdNew;
            using (var uiMutex = new Mutex(true, LifecycleManager.UIMutexName, out createdNew))
            {
                if (!createdNew)
                {
                    LifecycleManager.TryBringExistingUIToFront();
                    return 0;
                }

                try
                {
                    if (!File.Exists(dbPath))
                    {
                        MessageBox.Show(
                            Loc.Pick("未找到游戏数据库文件：\n" + dbPath + "\n请先运行「更新游戏数据.bat」。", "Game database file not found:\n" + dbPath + "\nPlease run the data updater first."),
                            Loc.Pick("风暴之城决策助手", "Against the Storm Helper"),
                            MessageBoxButton.OK, MessageBoxImage.Error);
                        return 1;
                    }

                    // Overlap game_db.json loading with WPF cold initialization
                    GameDatabase loadedDb = null;
                    Exception dbLoadEx = null;
                    var dbDone = new ManualResetEvent(false);
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        try { loadedDb = GameDatabase.LoadFromFile(dbPath); }
                        catch (Exception ex) { dbLoadEx = ex; }
                        finally { dbDone.Set(); }
                    });

                    var app = new Application();
                    app.DispatcherUnhandledException += (s, e) =>
                    {
                        MessageBox.Show(
                            Loc.Pick("程序发生异常：\n", "Unexpected error:\n") + e.Exception.Message,
                            Loc.Pick("风暴之城决策助手", "Against the Storm Helper"),
                            MessageBoxButton.OK, MessageBoxImage.Warning);
                        e.Handled = true;
                    };

                    dbDone.WaitOne();
                    dbDone.Dispose();
                    if (dbLoadEx != null) throw dbLoadEx;

                    var win = new MainWindow(loadedDb, SaveParser.DefaultSavePath, autoLaunched);
                    app.Run(win);
                    return 0;
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        Loc.Pick("启动失败：\n", "Failed to start:\n") + ex.ToString(),
                        Loc.Pick("风暴之城决策助手", "Against the Storm Helper"),
                        MessageBoxButton.OK, MessageBoxImage.Error);
                    return 1;
                }
            }
        }

        private static bool HasCjk(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] >= '\u4e00' && s[i] <= '\u9fff') return true;
            }
            return false;
        }

        private static bool EvalHasCjk(EvaluationResult ev)
        {
            if (ev == null) return false;
            if (HasCjk(ev.Title) || HasCjk(ev.Subtitle) || HasCjk(ev.TagSummary)) return true;
            if (ev.Dimensions.Any(d => HasCjk(d.Name))) return true;
            if (ev.Pros.Any(p => HasCjk(p)) || ev.Warnings.Any(w => HasCjk(w))) return true;
            if (ev.RecipeDiags.Any(r => HasCjk(r.OutputGoodZh) || HasCjk(r.StatusText) || r.SlotDetails.Any(HasCjk))) return true;
            return false;
        }

        private static int RunSelfTest(string dbPath, string reportPath, string exePath)
        {
            var sb = new StringBuilder();
            bool allPass = true;
            Action<bool, string> check = (ok, msg) =>
            {
                sb.AppendLine((ok ? "[PASS] " : "[FAIL] ") + msg);
                if (!ok) allPass = false;
            };

            string prevLang = Loc.CurrentLang;
            Loc.CurrentLang = "zh";
            try
            {
                var sw = Stopwatch.StartNew();
                var db = GameDatabase.LoadFromFile(dbPath);
                sw.Stop();
                sb.AppendLine("Loaded game_db.json in " + sw.ElapsedMilliseconds + " ms (v" + db.GameVersion + ", buildings=" + db.Buildings.Count + ", seasonal=" + db.SeasonalEffects.Count + ", relics=" + db.Relics.Count + ")");

                // Test 1: DB & Reverse Indexes
                BuildingInfo bakery;
                bool hasBakery = db.BuildingsById.TryGetValue("Bakery", out bakery);
                check(hasBakery && bakery.Recipes.Count == 3, "Test 1a: Bakery exists with 3 recipes (Biscuits, Pie, Pottery)");
                var flourProds = db.ProducersByGood.ContainsKey("[Crafting] Flour")
                    ? db.ProducersByGood["[Crafting] Flour"].Select(p => p.Building.ZhName).Distinct().ToList()
                    : new List<string>();
                check(flourProds.Count >= 3 && flourProds.Contains("雨水磨坊") && flourProds.Contains("杂货商"),
                    "Test 1b: Flour reverse index found " + flourProds.Count + " makers: " + string.Join(", ", flourProds));

                // Test 2: Live Save.save parsing (falls back to synthetic temp save on machines without an active game)
                string savePath = SaveParser.DefaultSavePath;
                string tempSavePath = null;
                try
                {
                    if (!File.Exists(savePath))
                    {
                        tempSavePath = Path.Combine(Path.GetTempPath(), "ats_helper_test_" + Guid.NewGuid().ToString("N") + ".save");
                        string synthJson = "{\"version\":\"1.11.5R\",\"conditions\":{\"biomeName\":\"Royal Woodlands\",\"reputationToWin\":14,\"reputationPenaltyToLoose\":14},\"gameplay\":{\"year\":1,\"season\":0},\"content\":{\"buildings\":[\"Woodcutters Camp\",\"Crude Workstation\",\"Makeshift Post\",\"Hearth\",\"Main Storage\",\"SmallFarm\",\"Rain Mill\",\"Bakery\",\"Carpenter\",\"Provisioner\"]},\"actors\":{\"currentRacesResolve\":{\"Human\":12.0,\"Beaver\":10.0},\"villagers\":[{\"race\":\"Human\"},{\"race\":\"Beaver\"}]}}";
                        File.WriteAllText(tempSavePath, synthJson, Encoding.UTF8);
                        savePath = tempSavePath;
                    }
                    sw.Restart();
                    GameStateContext realCtx = SaveParser.ParseSave(savePath, db);
                    sw.Stop();
                    sb.AppendLine("Parsed Save.save in " + sw.ElapsedMilliseconds + " ms" + (tempSavePath != null ? " (synthetic)" : ""));
                    check(!string.IsNullOrEmpty(realCtx.BiomeId), "Test 2a: Biome = " + realCtx.BiomeId + " (" + db.BiomeZh(realCtx.BiomeId) + ")");
                    check(realCtx.TotalPopulation > 0 && realCtx.RacePopulation.Count >= 1,
                        "Test 2b: Races (total " + realCtx.TotalPopulation + ") = " + string.Join(", ", realCtx.RacePopulation.Select(kv => db.RaceZh(kv.Key) + "x" + kv.Value)));
                    check(realCtx.DiscoveredFertileSoilCount >= 0, "Test 2c: Fog-safe fertile soil = " + realCtx.DiscoveredFertileSoilCount);
                    check(realCtx.UnlockedBuildings.Count >= 10, "Test 2d: Unlocked blueprints = " + realCtx.UnlockedBuildings.Count);
                    check(realCtx.ActiveCornerstones.Count >= 0, "Test 2e: Active cornerstones = " + realCtx.ActiveCornerstones.Count);
                    check(realCtx.Orders.Count >= 0, "Test 2f: Orders = " + realCtx.Orders.Count);
                    check(realCtx.StorageGoods.Count >= 0, "Test 2g: Storage goods tracked = " + realCtx.StorageGoods.Count + (realCtx.VisitingTrader != null ? ", Trader=" + realCtx.VisitingTrader.TraderName : ""));
                    check(sw.ElapsedMilliseconds < 1500, "Test 2h: Parse latency = " + sw.ElapsedMilliseconds + " ms");
                }
                finally
                {
                    if (tempSavePath != null && File.Exists(tempSavePath))
                    {
                        try { File.Delete(tempSavePath); } catch { }
                    }
                }

                var engine = new DecisionEngine(db);

                // Test 3: Scenario A — No flour maker / no clay -> Bakery flagged D-tier broken trap
                var scenA = new GameStateContext
                {
                    IsSimulated = true,
                    BiomeId = "Royal Woodlands",
                    Year = 1,
                    DiscoveredFertileSoilCount = 12
                };
                scenA.RacePopulation["Human"] = 5;
                scenA.RacePopulation["Beaver"] = 4;
                scenA.RacePopulation["Lizard"] = 4;
                scenA.UnlockedBuildings.Add("Woodcutters Camp");
                scenA.UnlockedBuildings.Add("Crude Workstation");
                scenA.UnlockedBuildings.Add("Makeshift Post");
                scenA.UnlockedBuildings.Add("SmallFarm");
                scenA.DiscoveredDeposits["Universal Node Herb Deposit - Small"] = new DiscoveredNodeSummary { ModelId = "Universal Node Herb Deposit - Small", Count = 2, TotalCharges = 40 };

                var evalBakeryA = engine.EvaluateBuilding("Bakery", scenA);
                var evalProvA = engine.EvaluateBuilding("Provisioner", scenA);
                sb.AppendLine("Scenario A -> Bakery=" + evalBakeryA.TotalScore + "(" + evalBakeryA.Tier + ", broken=" + evalBakeryA.IsBrokenChain + "), Provisioner=" + evalProvA.TotalScore + "(" + evalProvA.Tier + ")");
                check(evalBakeryA.IsBrokenChain && evalBakeryA.TotalScore <= 35 && evalBakeryA.Tier == "D",
                    "Test 3a: Bakery flagged as D-tier broken chain trap when no flour/clay (" + evalBakeryA.TotalScore + ")");
                check(evalBakeryA.Warnings.Any(w => w.Contains("面粉")), "Test 3b: Bakery warning explicitly mentions 面粉");
                check(evalProvA.TotalScore > evalBakeryA.TotalScore, "Test 3c: Provisioner ranks above broken Bakery");

                // Test 4: Scenario B — Bakery with Provisioner + roots/herbs
                var scenB = scenA.Clone();
                scenB.UnlockedBuildings.Add("Provisioner");
                scenB.DiscoveredDeposits["Universal Node Root Deposit - Small"] = new DiscoveredNodeSummary { ModelId = "Universal Node Root Deposit - Small", Count = 2, TotalCharges = 40 };
                scenB.UnlockedBuildings.Add("Forager's Camp");
                var evalBakeryB = engine.EvaluateBuilding("Bakery", scenB);
                check(!evalBakeryB.IsBrokenChain && evalBakeryB.TotalScore >= 65,
                    "Test 4: Bakery rises to high score when flour chain is complete (" + evalBakeryB.TotalScore + "/" + evalBakeryB.Tier + ")");

                // Test 5: Scenario C — Rain Mill rescuing broken Bakery
                var scenC = scenA.Clone();
                scenC.UnlockedBuildings.Add("Bakery");
                var evalRainMillC = engine.EvaluateBuilding("Rain Mill", scenC);
                check(evalRainMillC.IsRescueLink && evalRainMillC.Pros.Any(p => p.Contains("面包店") && p.Contains("面粉")),
                    "Test 5: Rain Mill triggers reverse rescue bonus for unlocked Bakery missing 面粉 (" + evalRainMillC.TotalScore + ")");

                // Test 6: Special terrain / spring hard constraints (Greenhouse, Clay Pit, Water Extractor)
                var noSoilNoSpring = scenA.Clone();
                noSoilNoSpring.Year = 3; // Past early-game biome potential window -> strict hard terrain gate
                noSoilNoSpring.DiscoveredFertileSoilCount = 0;
                var ghBad = engine.EvaluateBuilding("Greenhouse Workshop", noSoilNoSpring);
                var cpBad = engine.EvaluateBuilding("Clay Pit Workshop", noSoilNoSpring);
                var weBad = engine.EvaluateBuilding("Water Extractor", noSoilNoSpring);
                check(ghBad.IsBrokenChain && ghBad.Tier == "D" && cpBad.IsBrokenChain && cpBad.Tier == "D" && weBad.IsBrokenChain && weBad.Tier == "D",
                    "Test 6a: Greenhouse(" + ghBad.TotalScore + "), ClayPit(" + cpBad.TotalScore + "), WaterExtractor(" + weBad.TotalScore + ") all flagged D-tier when 0 soil / 0 spring");

                var withSpringAndSoil = scenA.Clone();
                withSpringAndSoil.DiscoveredFertileSoilCount = 12;
                withSpringAndSoil.DiscoveredSprings["Small Spring Drizzle"] = new DiscoveredNodeSummary { ModelId = "Small Spring Drizzle", Count = 1, TotalCharges = 0 };
                var ghGood = engine.EvaluateBuilding("Greenhouse Workshop", withSpringAndSoil);
                var weGood = engine.EvaluateBuilding("Water Extractor", withSpringAndSoil);
                check(!ghGood.IsBrokenChain && ghGood.TotalScore > ghBad.TotalScore && !weGood.IsBrokenChain && weGood.TotalScore > weBad.TotalScore,
                    "Test 6b: Greenhouse(" + ghGood.TotalScore + ") & WaterExtractor(" + weGood.TotalScore + ") jump sharply once soil & spring discovered");

                // Test 7: Weather Forest Mystery defense scoring (Bitter Rain / 雨夹雪)
                var stormCtx = scenA.Clone();
                stormCtx.HostilityLevel = 2;
                stormCtx.SeasonalMysteries.Add(new ActiveSeasonalMystery { ModelId = "Conditional Need Effect Bitter Rain", Season = 2, EffectiveMinHostility = 2, IsPositive = false, Status = "WillTriggerInStorm" });
                stormCtx.DiscoveredDeposits["Wood Node Flax - Small"] = new DiscoveredNodeSummary { ModelId = "Wood Node Flax - Small", Count = 2, TotalCharges = 40 };
                stormCtx.UnlockedBuildings.Add("Harvester Camp");
                var evalClothier = engine.EvaluateBuilding("Clothier", stormCtx);
                check(evalClothier.Pros.Any(p => p.Contains("雨夹雪")),
                    "Test 7: Clothier receives 雨夹雪 storm defense bonus! Score=" + evalClothier.TotalScore);

                // Test 8: Race resolve threshold/window & stacked rawGoodsProductionBonus
                var bonusCtx = scenB.Clone();
                bonusCtx.RawGoodsProductionBonus["[Vessel] Pottery"] = 4;
                bonusCtx.DiscoveredDeposits["Universal Node Clay Deposit - Small"] = new DiscoveredNodeSummary { ModelId = "Universal Node Clay Deposit - Small", Count = 2, TotalCharges = 40 };
                bonusCtx.UnlockedBuildings.Add("Stonecutter's Camp");
                bonusCtx.RaceStates["Lizard"] = new RaceLiveState { RaceId = "Lizard", Population = 10, CurrentResolve = 9.0, TargetResolve = 9.8, NextRepThreshold = 15.0, ProjectedStormResolve = 1.8 };
                var evalPotteryB = engine.EvaluateBuilding("Bakery", bonusCtx);
                check(evalPotteryB.Pros.Any(p => p.Contains("局内产量加成爆发")),
                    "Test 8: Bakery triggers live stacked bonus alert for Pottery +4! Score=" + evalPotteryB.TotalScore);

                // Test 9: Active Glade Event (Merchant Ship Wreck) & Ruin Anti-Repick (Ruined Carpenter)
                var ruinCtx = scenA.Clone();
                ruinCtx.DiscoveredRuinedBuildings.Add("Carpenter");
                ruinCtx.ActiveRelics.Add(new ActiveRelicState { Id = 1, ModelId = "Merchant Ship Wreck" });
                var evalCarpRuin = engine.EvaluateBuilding("Carpenter", ruinCtx);
                check(db.RelicsById.ContainsKey("Merchant Ship Wreck") && db.RelicsById["Merchant Ship Wreck"].Decisions.Count >= 2,
                    "Test 9a: Glade event 商船失事 loaded with " + db.RelicsById["Merchant Ship Wreck"].Decisions.Count + " decision paths");
                check(evalCarpRuin.Warnings.Any(w => w.Contains("废墟防重选")) && evalCarpRuin.TotalScore <= 35,
                    "Test 9b: Carpenter blocked with 废墟防重选 warning (" + evalCarpRuin.TotalScore + "/" + evalCarpRuin.Tier + ")");

                // Test 10: Auto-start & daemon check (only modifies registry if autostart was already opted in)
                if (LifecycleManager.IsAutoStartRegistered())
                {
                    LifecycleManager.SetAutoStart(true, exePath);
                    Thread.Sleep(800);
                    check(LifecycleManager.IsAutoStartRegistered() && LifecycleManager.IsDaemonRunning(),
                        "Test 10: AutoStart registry=True, DaemonRunning=" + LifecycleManager.IsDaemonRunning());
                }
                else
                {
                    check(LifecycleManager.LoadSettings() != null,
                        "Test 10: AutoStart not enabled on this machine; registry left untouched (settings OK)");
                }

                // Test 11: Flowchart Mind-map Graph Builder verification (Bakery & Flour)
                var bakeryGraph = ChainFlowchartView.BuildGraphData(db, engine, scenA, "Building", "Bakery", true);
                var flourGraph = ChainFlowchartView.BuildGraphData(db, engine, scenA, "Good", "[Crafting] Flour", true);
                check(bakeryGraph.Nodes.Count >= 6 && bakeryGraph.Edges.Count >= 5 && bakeryGraph.Nodes.Any(n => n.IsCenter && n.IsBroken),
                    "Test 11a: Bakery flowchart built (" + bakeryGraph.Nodes.Count + " nodes, " + bakeryGraph.Edges.Count + " edges, center flagged broken)");
                check(flourGraph.Nodes.Count >= 6 && flourGraph.Edges.Count >= 5,
                    "Test 11b: Flour flowchart built (" + flourGraph.Nodes.Count + " nodes, " + flourGraph.Edges.Count + " edges)");

                // Test 12: Self-contained synthetic OCR modal recognition & Year 1 Biome Potential Scoring
                var recognizer12 = new LiveScreenRecognizer();
                RecognizeResult ocrRes;
                using (var bp1Bmp = BuildSyntheticModalBitmap(
                    "声望奖励",
                    "你的声望增长了。你现在可以从女王提供的可用蓝图中选择一个。",
                    new string[] { "蒸馏厂", "厨房", "砖厂" },
                    "BP",
                    false, false, false))
                {
                    ocrRes = recognizer12.RecognizeFromBitmap(bp1Bmp, db);
                }
                var ocrIds = ocrRes.Cards.Select(c => c.Id).ToList();
                bool idOrderOk = ocrRes.DialogKind == RecognizedDialogKind.Blueprints
                    && ocrIds.Count == 3
                    && ocrIds[0] == "Distillery"
                    && ocrIds[1] == "Cookhouse"
                    && ocrIds[2] == "Brickyard";
                check(idOrderOk,
                    "Test 12a: OCR recognized " + ocrRes.DialogKind + " [" + string.Join(", ", ocrIds) + "] in " + ocrRes.ElapsedMs + " ms (lines=" + ocrRes.RawLinesCount + (string.IsNullOrEmpty(ocrRes.ErrorMessage) ? "" : ", err=" + ocrRes.ErrorMessage) + ")");
                if (!idOrderOk) sb.AppendLine("   OCR lines: " + string.Join(" | ", ocrRes.DebugLines));

                // 12b: Year 1 Royal Woodlands with Stamping Mill, 3x mushroom, 3x clay, 0 soil/ore
                var rwY1 = new GameStateContext
                {
                    IsSimulated = true,
                    BiomeId = "Royal Woodlands",
                    Year = 1,
                    DiscoveredFertileSoilCount = 0
                };
                rwY1.RacePopulation["Human"] = 5;
                rwY1.RacePopulation["Beaver"] = 4;
                rwY1.RacePopulation["Harpy"] = 3;
                rwY1.UnlockedBuildings.Add("Woodcutters Camp");
                rwY1.UnlockedBuildings.Add("Crude Workstation");
                rwY1.UnlockedBuildings.Add("Makeshift Post");
                rwY1.UnlockedBuildings.Add("Stamping Mill");
                rwY1.DiscoveredDeposits["Universal Node Mushroom Deposit - Small"] = new DiscoveredNodeSummary { ModelId = "Universal Node Mushroom Deposit - Small", Count = 3, TotalCharges = 45 };
                rwY1.DiscoveredDeposits["Universal Node Clay Deposit - Small"] = new DiscoveredNodeSummary { ModelId = "Universal Node Clay Deposit - Small", Count = 3, TotalCharges = 45 };
                rwY1.UnlockedBuildings.Add("Stonecutter's Camp");
                rwY1.UnlockedBuildings.Add("Herbalist's Camp");

                var evalCook = engine.EvaluateBuilding("Cookhouse", rwY1);
                var evalFarmY1 = engine.EvaluateBuilding("SmallFarm", rwY1);
                var evalMineY1 = engine.EvaluateBuilding("Mine", rwY1);
                check(!evalCook.IsBrokenChain && evalCook.TotalScore >= 55,
                    "Test 12b-1: Cookhouse healthy in Year 1 Royal Woodlands (" + evalCook.TotalScore + "/" + evalCook.Tier + ")");
                check(!evalFarmY1.IsBrokenChain && evalFarmY1.TotalScore >= 40 && evalFarmY1.Tier != "D" && evalCook.TotalScore > evalFarmY1.TotalScore && evalFarmY1.TotalScore > evalMineY1.TotalScore,
                    "Test 12b-2: SmallFarm gets Year 1 Royal Woodlands soil potential instead of D-tier trap (" + evalFarmY1.TotalScore + "/" + evalFarmY1.Tier + ", ranking Cookhouse > SmallFarm > Mine)");
                check(evalMineY1.IsBrokenChain && evalMineY1.Tier == "D",
                    "Test 12b-3: Mine stays D-tier impossible trap in Royal Woodlands (" + evalMineY1.TotalScore + "/" + evalMineY1.Tier + ")");

                // Test 13: Cornerstone & Order dialogs must NOT be misread as Blueprints ("女王的特使" appears in all dialogs)
                RecognizeResult rCs17;
                using (var csBmp = BuildSyntheticModalBitmap(
                    "选择一块基石",
                    "没有人能独自度过这场风暴。女王为你提供了一块基石，它将为你的城市奠定繁荣的基础。",
                    new string[] { "萨希达的私密食谱", "安全工作指南" },
                    "CS",
                    true, false, false))
                {
                    rCs17 = new LiveScreenRecognizer().RecognizeFromBitmap(csBmp, db);
                }
                var csIds = rCs17.Cards.Select(c => c.Id).ToList();
                bool ok13a = rCs17.DialogKind == RecognizedDialogKind.Cornerstones && csIds.Count == 2 && csIds[0] == "Accidental Jerky" && csIds[1] == "ProdSpeedForEducation";
                check(ok13a, "Test 13a: Cornerstone dialog -> " + rCs17.DialogKind + " [" + string.Join(", ", csIds) + "] in " + rCs17.ElapsedMs + " ms");
                if (!ok13a) sb.AppendLine("   OCR lines: " + string.Join(" | ", rCs17.DebugLines));

                RecognizeResult rOrd17;
                using (var ordBmp = BuildSyntheticModalBitmap(
                    "选择一个指令",
                    "女王给你下达了新指令，总督。挑选一个，剩下的将被送往其他定居点。",
                    new string[] { "设阱捕兽者", "大批量交付" },
                    "ORD",
                    false, false, false))
                {
                    rOrd17 = new LiveScreenRecognizer().RecognizeFromBitmap(ordBmp, db);
                }
                var ordIds = rOrd17.Cards.Select(c => c.Id).ToList();
                bool ok13b = rOrd17.DialogKind == RecognizedDialogKind.Orders && ordIds.Count == 2 && rOrd17.Cards[0].TitleZh == "设阱捕兽者" && rOrd17.Cards[1].TitleZh == "大批量交付";
                check(ok13b, "Test 13b: Order dialog -> " + rOrd17.DialogKind + " [" + string.Join(", ", ordIds) + "] in " + rOrd17.ElapsedMs + " ms");
                if (!ok13b) sb.AppendLine("   OCR lines: " + string.Join(" | ", rOrd17.DebugLines));

                // Test 14: HUD "指令" / "女王指令" must NOT hijack Blueprint modal or trigger fake Orders during gameplay
                RecognizeResult r14a;
                using (var bpHudBmp = BuildSyntheticModalBitmap(
                    "声望奖励",
                    "你的声望增长了。你现在可以从女王提供的可用蓝图中选择一个。",
                    new string[] { "雨水磨坊", "啤酒厂", "锯木场" },
                    "BP",
                    false, true, false))
                {
                    r14a = new LiveScreenRecognizer().RecognizeFromBitmap(bpHudBmp, db);
                }
                var ids14a = r14a.Cards.Select(c => c.Id).ToList();
                bool ok14a = r14a.DialogKind == RecognizedDialogKind.Blueprints
                    && ids14a.Count == 3
                    && ids14a[0] == "Rain Mill"
                    && ids14a[1] == "Brewery"
                    && ids14a[2] == "Lumbermill";
                check(ok14a, "Test 14a: Blueprint modal with HUD 指令 visible -> " + r14a.DialogKind + " [" + string.Join(", ", ids14a) + "] in " + r14a.ElapsedMs + " ms");
                if (!ok14a) sb.AppendLine("   OCR lines: " + string.Join(" | ", r14a.DebugLines));

                RecognizeResult r14b;
                using (var hudOnlyBmp = BuildSyntheticModalBitmap(
                    "",
                    "",
                    new string[0],
                    "",
                    false, true, true))
                {
                    r14b = new LiveScreenRecognizer().RecognizeFromBitmap(hudOnlyBmp, db);
                }
                bool ok14b = r14b.DialogKind == RecognizedDialogKind.None && r14b.Cards.Count == 0;
                check(ok14b, "Test 14b: HUD-only 女王指令 + 指令 tracker ignored -> " + r14b.DialogKind + " (cards=" + r14b.Cards.Count + ") in " + r14b.ElapsedMs + " ms");
                if (!ok14b) sb.AppendLine("   OCR lines: " + string.Join(" | ", r14b.DebugLines));

                // Test 15: Startup / Launch Optimization Verification
                var pollSw = Stopwatch.StartNew();
                for (int pi = 0; pi < 100; pi++)
                    LifecycleManager.IsGameRunning();
                pollSw.Stop();
                check(pollSw.ElapsedMilliseconds < 150,
                    "Test 15a: 100x IsGameRunning() took " + pollSw.ElapsedMilliseconds + " ms (" + (pollSw.ElapsedMilliseconds / 100.0).ToString("0.00") + " ms/call)");

                RecognizeResult r15b;
                using (var raw15 = BuildSyntheticModalBitmap(
                    "声望奖励",
                    "你的声望增长了。你现在可以从女王提供的可用蓝图中选择一个。",
                    new string[] { "雨水磨坊", "啤酒厂", "锯木场" },
                    "BP",
                    false, true, false))
                {
                    int fw = raw15.Width, fh = raw15.Height;
                    int cx = (int)(fw * 0.12), cy = (int)(fh * 0.02);
                    int cw = Math.Min(fw - cx, (int)(fw * 0.68));
                    int ch = Math.Min(fh - cy, (int)(fh * 0.94));
                    using (var crop = new Bitmap(cw, ch, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                    {
                        using (var g = Graphics.FromImage(crop))
                        {
                            g.DrawImage(raw15, new Rectangle(0, 0, cw, ch), new Rectangle(cx, cy, cw, ch), GraphicsUnit.Pixel);
                        }
                        r15b = new LiveScreenRecognizer().RecognizeFromCroppedBitmap(crop, db, cx, cy, fw, fh);
                    }
                }
                var ids15b = r15b.Cards.Select(c => c.Id).ToList();
                bool ok15b = r15b.DialogKind == RecognizedDialogKind.Blueprints
                    && ids15b.Count == 3
                    && ids15b[0] == "Rain Mill"
                    && ids15b[1] == "Brewery"
                    && ids15b[2] == "Lumbermill";
                check(ok15b, "Test 15b: 1:1 cropped OCR -> " + r15b.DialogKind + " [" + string.Join(", ", ids15b) + "] in " + r15b.ElapsedMs + " ms");

                var origSettings = LifecycleManager.LoadSettings();
                var testSettings = LifecycleManager.LoadSettings();
                testSettings.WindowOpacity = 0.32;
                LifecycleManager.SaveSettings(testSettings);
                var reloaded = LifecycleManager.LoadSettings();
                LifecycleManager.SaveSettings(origSettings);
                check(Math.Abs(reloaded.WindowOpacity - 0.32) < 0.001,
                    "Test 15c: LoadSettings preserves opacity 0.32 (got " + reloaded.WindowOpacity.ToString("0.00") + ")");

                // Test 16: Comprehensive Map Characteristics & World Map Modifiers
                var modCtx = new GameStateContext { IsSimulated = true, BiomeId = "Royal Woodlands", Year = 1, DiscoveredFertileSoilCount = 0, GrassAmountRatio = 0.0, IsSpringsBlocked = true, IsOrdersBlocked = true };
                modCtx.RacePopulation["Human"] = 5; modCtx.RacePopulation["Beaver"] = 4; modCtx.RacePopulation["Harpy"] = 3;
                var farmNoGrass = engine.EvaluateBuilding("SmallFarm", modCtx);
                var rainDry = engine.EvaluateBuilding("Rain Catcher", modCtx);
                var effOrderBlocked = engine.EvaluateEffect("HP for Impatience", modCtx);
                check(farmNoGrass.IsBrokenChain && farmNoGrass.Tier == "D" && farmNoGrass.Warnings.Any(w => w.Contains("倍率已归零")),
                    "Test 16a-1: GrassAmountRatio=0 blocks SmallFarm even in Year 1 Royal Woodlands (" + farmNoGrass.TotalScore + "/" + farmNoGrass.Tier + ")");
                check(rainDry.Pros.Any(p => p.Contains("旱地")),
                    "Test 16a-2: IsSpringsBlocked boosts Rain Catcher with 旱地 bonus (" + rainDry.TotalScore + ")");
                check(effOrderBlocked.Warnings.Any(w => w.Contains("禁用")),
                    "Test 16a-3: IsOrdersBlocked penalizes 女王的礼物 (" + effOrderBlocked.TotalScore + ")");

                var wasteCtx = new GameStateContext { IsSimulated = true, BiomeId = "Wasteland", Year = 1 };
                wasteCtx.RacePopulation["Human"] = 5; wasteCtx.RacePopulation["Lizard"] = 4; wasteCtx.RacePopulation["Harpy"] = 3;
                wasteCtx.UnlockedBuildings.Add("Woodcutters Camp");
                wasteCtx.UnlockedBuildings.Add("Crude Workstation");
                wasteCtx.DiscoveredOres["Copper Ore"] = new DiscoveredNodeSummary { ModelId = "Copper Ore", Count = 2, TotalCharges = 40 };
                var wasteMine = engine.EvaluateBuilding("Mine", wasteCtx);
                var wasteToolCtx = wasteCtx.Clone();
                wasteToolCtx.UnlockedBuildings.Add("Mine");
                wasteToolCtx.UnlockedBuildings.Add("Smelter");
                var wasteTool = engine.EvaluateBuilding("Toolshop", wasteToolCtx);
                check(wasteMine.Pros.Any(p => p.Contains("雷疫碎片")) && wasteTool.Pros.Any(p => p.Contains("皇家采矿业务")),
                    "Test 16b-1: Wasteland Mine(雷疫碎片=" + wasteMine.TotalScore + ") & Toolshop(搬运车=" + wasteTool.TotalScore + ")");

                var poroCtx = new GameStateContext { IsSimulated = true, BiomeId = "Poro Biome", Year = 1, DiscoveredFertileSoilCount = 0 };
                poroCtx.RacePopulation["Human"] = 5; poroCtx.RacePopulation["Harpy"] = 3;
                var poroFarm = engine.EvaluateBuilding("SmallFarm", poroCtx);
                var poroRain = engine.EvaluateBuilding("Rain Catcher", poroCtx);
                check(!poroFarm.IsBrokenChain && poroFarm.Warnings.Any(w => w.Contains("羽喙兽")) && poroRain.Pros.Any(p => p.Contains("竹林平原")),
                    "Test 16b-2: Poro Biome keeps Y1 SmallFarm viable (" + poroFarm.TotalScore + "/" + poroFarm.Tier + ") & boosts Rain Catcher (" + poroRain.TotalScore + ")");

                var caveCtx = new GameStateContext { IsSimulated = true, BiomeId = "Cave", Year = 1 };
                caveCtx.RacePopulation["Human"] = 5; caveCtx.RacePopulation["Harpy"] = 3;
                var caveTradeEff = engine.EvaluateEffect("Reputation from Trade", caveCtx);
                check(caveTradeEff.Pros.Any(p => p.Contains("乱石峡谷")),
                    "Test 16b-3: Cave boosts trade cornerstone (" + caveTradeEff.TotalScore + ")");

                // Test 17: Automatic Choice Button Hit-Testing & Auto-Picked Order Synergy
                var hit17a1 = LiveScreenRecognizer.HitTestSelectButton(r15b, r15b.Cards[0].NormX, r15b.Cards[0].SelectBtnCenterY, r15b.Cards[0].NormX, r15b.Cards[0].SelectBtnCenterY);
                var hit17a2 = LiveScreenRecognizer.HitTestSelectButton(r15b, r15b.Cards[1].NormX, r15b.Cards[1].SelectBtnCenterY, r15b.Cards[1].NormX, r15b.Cards[1].SelectBtnCenterY);
                var hit17a3 = LiveScreenRecognizer.HitTestSelectButton(r15b, r15b.Cards[2].NormX, r15b.Cards[2].SelectBtnCenterY, r15b.Cards[2].NormX, r15b.Cards[2].SelectBtnCenterY);
                var hit17aClose = LiveScreenRecognizer.HitTestSelectButton(r15b, 0.73, 0.10, 0.73, 0.10);
                check(hit17a1 != null && hit17a1.Id == "Rain Mill"
                    && hit17a2 != null && hit17a2.Id == "Brewery"
                    && hit17a3 != null && hit17a3.Id == "Lumbermill"
                    && hit17aClose == null,
                    "Test 17a: Blueprint Select hit-test mapped all 3 cards & rejected close button");

                var hit17b1 = LiveScreenRecognizer.HitTestSelectButton(rCs17, rCs17.Cards[0].NormX, rCs17.Cards[0].SelectBtnCenterY, rCs17.Cards[0].NormX, rCs17.Cards[0].SelectBtnCenterY);
                var hit17b2 = LiveScreenRecognizer.HitTestSelectButton(rCs17, rCs17.Cards[1].NormX, rCs17.Cards[1].SelectBtnCenterY, rCs17.Cards[1].NormX, rCs17.Cards[1].SelectBtnCenterY);
                var hit17bDecline = LiveScreenRecognizer.HitTestSelectButton(rCs17, rCs17.Cards[0].NormX, 0.935, rCs17.Cards[0].NormX, 0.935);
                var hit17bReroll = LiveScreenRecognizer.HitTestSelectButton(rCs17, rCs17.Cards[1].NormX, 0.935, rCs17.Cards[1].NormX, 0.935);
                check(hit17b1 != null && hit17b1.Id == "Accidental Jerky"
                    && hit17b2 != null && hit17b2.Id == "ProdSpeedForEducation"
                    && hit17bDecline == null && hit17bReroll == null,
                    "Test 17b: Cornerstone Select hit-test matched both cards & rejected 拒绝/重选 (bottomRowY=" + rCs17.BottomActionRowY.ToString("0.00") + ")");

                var hit17c = LiveScreenRecognizer.HitTestSelectButton(rOrd17, rOrd17.Cards[0].NormX, rOrd17.Cards[0].SelectBtnCenterY, rOrd17.Cards[0].NormX, rOrd17.Cards[0].SelectBtnCenterY);
                var ordSynCtx = new GameStateContext { IsSimulated = true, BiomeId = "Royal Woodlands", Year = 1 };
                ordSynCtx.RacePopulation["Lizard"] = 5;
                ordSynCtx.DiscoveredDeposits["Universal Node Meat Deposit - Small"] = new DiscoveredNodeSummary { ModelId = "Universal Node Meat Deposit - Small", Count = 2, TotalCharges = 30 };
                ordSynCtx.ManualTempOrders.Add("IB Lizards");
                var evalTrapper = engine.EvaluateBuilding("Trapper's Camp", ordSynCtx);
                check(hit17c != null && hit17c.TitleZh == "设阱捕兽者"
                    && evalTrapper.Pros.Any(p => p.Contains("直接达成进行中指令") && p.Contains("设阱捕兽者")),
                    "Test 17c: Order Select hit-test -> 设阱捕兽者 & boosts Trapper's Camp (" + evalTrapper.TotalScore + "/" + evalTrapper.Tier + ")");

                // Test 18: Custom Rainpunk multi-resolution ICO & embedded executable icon
                string icoPath = Path.Combine(Path.GetDirectoryName(exePath) ?? ".", "assets", "app.ico");
                if (File.Exists(icoPath))
                {
                    byte[] icoBytes = File.ReadAllBytes(icoPath);
                    bool headerOk = icoBytes.Length > 4096
                        && BitConverter.ToUInt16(icoBytes, 0) == 0
                        && BitConverter.ToUInt16(icoBytes, 2) == 1
                        && BitConverter.ToUInt16(icoBytes, 4) >= 6;
                    bool has256Png = false;
                    int count = headerOk ? BitConverter.ToUInt16(icoBytes, 4) : 0;
                    for (int ii = 0; ii < count; ii++)
                    {
                        int off = 6 + ii * 16;
                        if (off + 16 <= icoBytes.Length && icoBytes[off] == 0 && icoBytes[off + 1] == 0 && BitConverter.ToUInt16(icoBytes, off + 6) == 32)
                        {
                            uint imgOff = BitConverter.ToUInt32(icoBytes, off + 12);
                            if (imgOff + 4 <= icoBytes.Length && icoBytes[imgOff] == 0x89 && icoBytes[imgOff + 1] == 0x50)
                                has256Png = true;
                        }
                    }
                    check(headerOk && has256Png,
                        "Test 18a: assets/app.ico valid (" + icoBytes.Length + " bytes, " + count + " sizes, 256x256 PNG=" + has256Png + ")");
                }
                else
                {
                    check(false, "Test 18a: assets/app.ico missing at " + icoPath);
                }

                using (var assoc = System.Drawing.Icon.ExtractAssociatedIcon(exePath))
                {
                    check(assoc != null && assoc.Width >= 16 && assoc.Height >= 16,
                        "Test 18b: Embedded EXE icon extracted (" + (assoc != null ? (assoc.Width + "x" + assoc.Height) : "null") + ")");
                }

                // Test 19: Complete English Localization, Score Parity, Flowchart & Bilingual OCR
                bool allEnNames = db.Buildings.Where(b => b.IsActive).All(b => !string.IsNullOrEmpty(b.EnName))
                    && db.Goods.All(g => !string.IsNullOrEmpty(g.EnName))
                    && db.Races.All(r => !string.IsNullOrEmpty(r.EnName))
                    && db.Biomes.All(bm => !string.IsNullOrEmpty(bm.EnName))
                    && db.Orders.All(o => !string.IsNullOrEmpty(o.EnName))
                    && db.SeasonalEffects.All(se => !string.IsNullOrEmpty(se.EnName))
                    && db.Relics.All(rl => !string.IsNullOrEmpty(rl.EnName));
                EffectInfo effAj, effEdu;
                bool hasEnDescs = db.EffectsById.TryGetValue("Accidental Jerky", out effAj) && !string.IsNullOrEmpty(effAj.DescEn) && !HasCjk(effAj.DescEn)
                    && db.EffectsById.TryGetValue("ProdSpeedForEducation", out effEdu) && !string.IsNullOrEmpty(effEdu.DescEn) && !HasCjk(effEdu.DescEn);
                check(allEnNames && hasEnDescs,
                    "Test 19a: All DB entity types have EnName & key cornerstone DescEn verified (no CJK)");

                var zhBakery = engine.EvaluateBuilding("Bakery", scenA);
                var zhRainMill = engine.EvaluateBuilding("Rain Mill", scenC);
                var zhEff = engine.EvaluateEffect("Accidental Jerky", scenB);
                var zhOrd = engine.EvaluateOrder("IB Lizards", null, ordSynCtx);
                var zhHealth = engine.BuildHealthReport(scenA);

                Loc.CurrentLang = "en";
                var enBakery = engine.EvaluateBuilding("Bakery", scenA);
                var enRainMill = engine.EvaluateBuilding("Rain Mill", scenC);
                var enEff = engine.EvaluateEffect("Accidental Jerky", scenB);
                var enOrd = engine.EvaluateOrder("IB Lizards", null, ordSynCtx);
                var enHealth = engine.BuildHealthReport(scenA);

                bool parityOk = enBakery.TotalScore == zhBakery.TotalScore && enBakery.Tier == zhBakery.Tier
                    && enRainMill.TotalScore == zhRainMill.TotalScore && enRainMill.Tier == zhRainMill.Tier
                    && enEff.TotalScore == zhEff.TotalScore && enEff.Tier == zhEff.Tier
                    && enOrd.TotalScore == zhOrd.TotalScore && enOrd.Tier == zhOrd.Tier
                    && enHealth.Count == zhHealth.Count;
                bool zeroCjkEval = !EvalHasCjk(enBakery) && !EvalHasCjk(enRainMill) && !EvalHasCjk(enEff) && !EvalHasCjk(enOrd)
                    && !enHealth.Any(h => HasCjk(h.Category) || HasCjk(h.Title) || HasCjk(h.Detail));
                check(parityOk && zeroCjkEval,
                    "Test 19b: EN score parity (" + enBakery.TotalScore + "/" + enRainMill.TotalScore + "/" + enEff.TotalScore + "/" + enOrd.TotalScore + ") & zero CJK in evaluations/health");
                if (!zeroCjkEval)
                {
                    sb.AppendLine("   CJK leak check -> bakery=" + EvalHasCjk(enBakery) + ", mill=" + EvalHasCjk(enRainMill) + ", eff=" + EvalHasCjk(enEff) + ", ord=" + EvalHasCjk(enOrd)
                        + ", health=" + enHealth.Any(h => HasCjk(h.Category) || HasCjk(h.Title) || HasCjk(h.Detail)));
                }

                var enFlow = ChainFlowchartView.BuildGraphData(db, engine, scenA, "Building", "Bakery", true);
                bool flowOk = enFlow.Nodes.Count >= 6
                    && enFlow.Nodes.Any(n => n.Title.Contains("Bakery"))
                    && enFlow.Nodes.Any(n => n.Title.Contains("Flour"))
                    && !enFlow.Nodes.Any(n => HasCjk(n.Title) || HasCjk(n.Subtitle) || HasCjk(n.BadgeText));
                check(flowOk, "Test 19c: EN Flowchart built (" + enFlow.Nodes.Count + " nodes, mentions Bakery & Flour, zero CJK)");

                RecognizeResult enBpRes, enCsRes, enOrdRes;
                using (var enBpBmp = BuildSyntheticModalBitmapEn(
                    "Reputation Bonus",
                    "Your renown grows. You can now choose from one of the available blueprints.",
                    new string[] { "Rain Mill", "Brewery", "Lumbermill" },
                    "BP", false))
                {
                    enBpRes = new LiveScreenRecognizer().RecognizeFromBitmap(enBpBmp, db);
                }
                using (var enCsBmp = BuildSyntheticModalBitmapEn(
                    "CHOOSE A CORNERSTONE",
                    "No one can weather the storm alone. The Queen offers you a cornerstone.",
                    new string[] { "Sahilda's Secret Cookbook", "Work Safety Guide" },
                    "CS", true))
                {
                    enCsRes = new LiveScreenRecognizer().RecognizeFromBitmap(enCsBmp, db);
                }
                using (var enOrdBmp = BuildSyntheticModalBitmapEn(
                    "Choose an order",
                    "The crown sends you new orders, viceroy. Pick one, and the rest will go to the other settlements.",
                    new string[] { "Trappers", "Big Delivery" },
                    "ORD", false))
                {
                    enOrdRes = new LiveScreenRecognizer().RecognizeFromBitmap(enOrdBmp, db);
                }

                var enBpIds = enBpRes.Cards.Select(c => c.Id).ToList();
                var enCsIds = enCsRes.Cards.Select(c => c.Id).ToList();
                var enOrdIds = enOrdRes.Cards.Select(c => c.Id).ToList();
                var enHitBp = enBpRes.Cards.Count > 0 ? LiveScreenRecognizer.HitTestSelectButton(enBpRes, enBpRes.Cards[0].NormX, enBpRes.Cards[0].SelectBtnCenterY, enBpRes.Cards[0].NormX, enBpRes.Cards[0].SelectBtnCenterY) : null;
                var enHitDecline = enCsRes.Cards.Count > 0 ? LiveScreenRecognizer.HitTestSelectButton(enCsRes, enCsRes.Cards[0].NormX, 0.935, enCsRes.Cards[0].NormX, 0.935) : null;
                var enHitReroll = enCsRes.Cards.Count > 1 ? LiveScreenRecognizer.HitTestSelectButton(enCsRes, enCsRes.Cards[1].NormX, 0.935, enCsRes.Cards[1].NormX, 0.935) : null;
                bool ok19d = enBpRes.DialogKind == RecognizedDialogKind.Blueprints && enBpIds.Count == 3 && enBpIds[0] == "Rain Mill" && enBpIds[1] == "Brewery" && enBpIds[2] == "Lumbermill"
                    && enCsRes.DialogKind == RecognizedDialogKind.Cornerstones && enCsIds.Count == 2 && enCsIds[0] == "Accidental Jerky" && enCsIds[1] == "ProdSpeedForEducation"
                    && enOrdRes.DialogKind == RecognizedDialogKind.Orders && enOrdIds.Count == 2 && enOrdIds[0] == "IB Lizards" && enOrdIds[1] == "IB Building Packs"
                    && enHitBp != null && enHitBp.Id == "Rain Mill" && enHitDecline == null && enHitReroll == null;
                check(ok19d, "Test 19d: EN OCR modals BP[" + string.Join(",", enBpIds) + "] CS[" + string.Join(",", enCsIds) + "] ORD[" + string.Join(",", enOrdIds) + "] & Pick/Decline hit-test");
                if (!ok19d)
                {
                    sb.AppendLine("   EN BP lines: " + string.Join(" | ", enBpRes.DebugLines));
                    sb.AppendLine("   EN CS lines: " + string.Join(" | ", enCsRes.DebugLines));
                    sb.AppendLine("   EN ORD lines: " + string.Join(" | ", enOrdRes.DebugLines));
                }
            }
            catch (Exception ex)
            {
                check(false, "Unhandled exception during self-test: " + ex.ToString());
            }
            finally
            {
                Loc.CurrentLang = prevLang;
            }

            sb.AppendLine("OVERALL: " + (allPass ? "ALL TESTS PASSED" : "SOME TESTS FAILED"));
            File.WriteAllText(reportPath, sb.ToString(), Encoding.UTF8);
            Console.WriteLine(sb.ToString());
            return allPass ? 0 : 1;
        }

        private static Bitmap BuildSyntheticModalBitmap(
            string title,
            string envoyLine,
            string[] cardTitles,
            string mode,
            bool addBottomDeclineReroll,
            bool addHudOrderTracker,
            bool addTopLeftOrderText)
        {
            const int W = 1600;
            const int H = 1000;
            var bmp = new Bitmap(W, H, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(255, 20, 29, 23));
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

                var sfCenter = new StringFormat { Alignment = StringAlignment.Center };
                using (var titleFont = new Font("Microsoft YaHei", 28f, System.Drawing.FontStyle.Bold))
                using (var cardFont = new Font("Microsoft YaHei", 22f, System.Drawing.FontStyle.Bold))
                using (var bodyFont = new Font("Microsoft YaHei", 16f, System.Drawing.FontStyle.Regular))
                using (var btnFont = new Font("Microsoft YaHei", 17f, System.Drawing.FontStyle.Bold))
                using (var goldBrush = new SolidBrush(Color.FromArgb(255, 230, 195, 110)))
                using (var whiteBrush = new SolidBrush(Color.White))
                {
                    if (!string.IsNullOrEmpty(title))
                        g.DrawString(title, titleFont, whiteBrush, W * 0.44f, H * 0.06f, sfCenter);

                    if (!string.IsNullOrEmpty(envoyLine))
                    {
                        g.DrawString("女王的特使", bodyFont, goldBrush, W * 0.20f, H * 0.16f);
                        g.DrawString(envoyLine, bodyFont, whiteBrush, W * 0.20f, H * 0.21f);
                    }

                    if (cardTitles != null && cardTitles.Length > 0)
                    {
                        float[] centers = cardTitles.Length == 2
                            ? new float[] { 0.28f, 0.50f }
                            : new float[] { 0.22f, 0.42f, 0.62f };

                        for (int i = 0; i < cardTitles.Length; i++)
                        {
                            float cx = W * centers[i];
                            float titleY = (mode == "ORD") ? H * 0.38f : H * 0.50f;
                            g.DrawString(cardTitles[i], cardFont, goldBrush, cx, titleY, sfCenter);

                            if (mode == "BP")
                            {
                                g.DrawString("可生产：", bodyFont, whiteBrush, cx, H * 0.64f, sfCenter);
                                g.DrawString("雨发动机：细雨季雨水", bodyFont, whiteBrush, cx, H * 0.72f, sfCenter);
                            }
                            else if (mode == "ORD")
                            {
                                g.DrawString("目标", bodyFont, whiteBrush, cx, H * 0.46f, sfCenter);
                                g.DrawString("奖励", bodyFont, whiteBrush, cx, H * 0.60f, sfCenter);
                            }

                            g.DrawString("选择", btnFont, whiteBrush, cx, H * 0.84f, sfCenter);
                        }
                    }

                    if (addBottomDeclineReroll)
                    {
                        g.DrawString("拒绝", btnFont, whiteBrush, W * 0.28f, H * 0.92f, sfCenter);
                        g.DrawString("重选 (0)", btnFont, whiteBrush, W * 0.50f, H * 0.92f, sfCenter);
                    }

                    if (addHudOrderTracker)
                    {
                        g.DrawString("指令", bodyFont, whiteBrush, W * 0.84f, H * 0.03f);
                        g.DrawString("解决问题", bodyFont, whiteBrush, W * 0.84f, H * 0.12f);
                        g.DrawString("探险之旅", bodyFont, whiteBrush, W * 0.84f, H * 0.19f);
                    }

                    if (addTopLeftOrderText)
                    {
                        g.DrawString("女王指令", cardFont, whiteBrush, W * 0.02f, H * 0.04f);
                    }
                }
            }
            return bmp;
        }

        private static Bitmap BuildSyntheticModalBitmapEn(
            string title,
            string envoyLine,
            string[] cardTitles,
            string mode,
            bool addBottomDeclineReroll)
        {
            const int W = 1600;
            const int H = 1000;
            var bmp = new Bitmap(W, H, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(255, 20, 29, 23));
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

                var sfCenter = new StringFormat { Alignment = StringAlignment.Center };
                using (var titleFont = new Font("Arial", 28f, System.Drawing.FontStyle.Bold))
                using (var cardFont = new Font("Arial", 21f, System.Drawing.FontStyle.Bold))
                using (var bodyFont = new Font("Arial", 16f, System.Drawing.FontStyle.Regular))
                using (var btnFont = new Font("Arial", 18f, System.Drawing.FontStyle.Bold))
                using (var goldBrush = new SolidBrush(Color.FromArgb(255, 230, 195, 110)))
                using (var whiteBrush = new SolidBrush(Color.White))
                {
                    if (!string.IsNullOrEmpty(title))
                        g.DrawString(title, titleFont, whiteBrush, W * 0.44f, H * 0.06f, sfCenter);

                    if (!string.IsNullOrEmpty(envoyLine))
                    {
                        g.DrawString("The Queen's Envoy", bodyFont, goldBrush, W * 0.20f, H * 0.16f);
                        g.DrawString(envoyLine, bodyFont, whiteBrush, W * 0.20f, H * 0.21f);
                    }

                    if (cardTitles != null && cardTitles.Length > 0)
                    {
                        float[] centers = cardTitles.Length == 2
                            ? new float[] { 0.25f, 0.59f }
                            : new float[] { 0.22f, 0.44f, 0.66f };

                        for (int i = 0; i < cardTitles.Length; i++)
                        {
                            float cx = W * centers[i];
                            float titleY = (mode == "ORD") ? H * 0.38f : H * 0.50f;
                            g.DrawString(cardTitles[i], cardFont, whiteBrush, cx, titleY, sfCenter);

                            if (mode == "BP")
                            {
                                g.DrawString("Can produce:", bodyFont, whiteBrush, cx, H * 0.64f, sfCenter);
                                g.DrawString("Rain engine: Drizzle Water", bodyFont, whiteBrush, cx, H * 0.72f, sfCenter);
                            }
                            else if (mode == "ORD")
                            {
                                g.DrawString("Objective", bodyFont, whiteBrush, cx, H * 0.46f, sfCenter);
                                g.DrawString("Rewards", bodyFont, whiteBrush, cx, H * 0.60f, sfCenter);
                            }

                            g.DrawString("Pick", btnFont, whiteBrush, cx, H * 0.84f, sfCenter);
                        }
                    }

                    if (addBottomDeclineReroll)
                    {
                        g.DrawString("Decline", btnFont, whiteBrush, W * 0.25f, H * 0.92f, sfCenter);
                        g.DrawString("Reroll (0)", btnFont, whiteBrush, W * 0.59f, H * 0.92f, sfCenter);
                    }
                }
            }
            return bmp;
        }
    }
}
