using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace LoopRogue
{
    /// <summary>무한 모드(12-04 사용자 "로그라이크 컨텐츠 - 무한 모드, 층마다 랜덤 보스, 특성 활용").
    /// 로비 문에서 언제든 들어간다. 누구나 같은 처음 상태(레벨 1·장비 없음·유물 없음·특성 없음)로 시작해서
    /// 한 층 = 일반 방 RoomsPerFloor개 + 랜덤 보스방. 방에서 파밍해 성장한다 - 레벨업 카드는 손해 없이(LevelSystem),
    /// 장비는 상점 뽑기 대신 방·보스에서 떨어지고(TryDropEquipment), 유물은 방을 비울 때 확률로·보스를 잡으면 반드시 고른다.
    /// 보스를 잡으면 특성 3개 중 1개를 이번 판에만 배운다. 죽으면 끝 - 최고 층 기록과 마석 보상만 본편 저장에 남는다.
    /// 저장은 Prefs 임시 슬롯(Prefs.Sandbox)에 따로 해서 본편 진행(레벨·장비·유물·특성·골드)을 전혀 건드리지 않는다.</summary>
    public static class Endless
    {
        public static bool Active { get; private set; }

        /// <summary>지금 층(1부터 끝없이).</summary>
        public static int Floor { get; private set; } = 1;

        /// <summary>이번 판 보스 층 - 같은 보스가 연달아 나오지 않게.</summary>
        private static int _lastBoss;

        /// <summary>이번 층 보스(HUD 표시용).</summary>
        public static int CurrentBoss => Mathf.Max(1, _lastBoss);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Active = false;
            Prefs.Sandbox = false;
        }

        public const int RoomsPerFloor = 4;

        /// <summary>방을 비울 때 유물 고르기가 나올 확률(이미 가진 유물이 많아지면 후보가 줄어든다).</summary>
        public const float RoomRelicChance = 0.12f;

        /// <summary>방을 비울 때 장비가 떨어질 확률(보스는 항상).</summary>
        public const float RoomEquipChance = 0.35f;

        /// <summary>층을 하나 깰 때마다 본편에 주는 마석.</summary>
        public const int StonesPerFloor = 1;

        private const string BestKey = "LoopRogue_EndlessBest"; // 본편 슬롯(임시 슬롯에서도 그대로 통과 - Prefs.PassThroughSandbox)

        private static readonly System.Random Rng = new System.Random();

        /// <summary>본편 기록 - 가장 높이 올라간 층(0 = 아직 안 해 봄).</summary>
        public static int Best => Prefs.GetInt(BestKey, 0);

        /// <summary>방 구성(몹 종류·바닥 그림·보상 배율)에 쓰는 본편 층 - 10층 위로는 10층 그대로에 체력·공격력만 더 곱한다(OverScale).</summary>
        public static int ContentStage => Mathf.Clamp(Floor, 1, StageProgress.MaxStage);

        /// <summary>10층을 넘은 층 수만큼 본편 층 성장률을 더 곱한다.</summary>
        public static float OverScale => Floor <= StageProgress.MaxStage ? 1f : StageScaling.EnemyMultiplier(Floor - StageProgress.MaxStage + 1);

        /// <summary>타이틀 "무한 모드" 버튼(슬롯 고른 뒤) → 무한 모드. 임시 슬롯을 비우고 처음 상태로 Main에 들어간다.</summary>
        public static void Begin()
        {
            Active = true;
            Floor = 1;
            _lastBoss = 0;
            EndlessBoons.ResetRun();
            EndlessSkills.ResetRun();
            Prefs.Sandbox = true;
            Prefs.DeleteAll(); // 임시 슬롯만(지난 판 찌꺼기)
            Prefs.Save();
            SaveReset.ReloadAll();
            StageProgress.SelectStage(ContentStage);
            PlayLog.Note("무한 모드 시작");
            UnityEngine.SceneManagement.SceneManager.LoadScene("Main");
        }

        /// <summary>판이 끝났다(죽음·포기) - 임시 슬롯을 닫고 본편 저장에 기록·보상을 남긴 뒤 로비(또는 타이틀)로.</summary>
        public static void End(bool toTitle = false)
        {
            if (!Active)
                return;
            var cleared = Floor - 1;
            Prefs.Sandbox = false;
            Active = false;
            SaveReset.ReloadAll();
            if (Floor > Best)
                Prefs.SetInt(BestKey, Floor);
            if (cleared > 0)
                ManaStoneWallet.Add(cleared * StonesPerFloor);
            Prefs.Save();
            PlayLog.Note($"무한 모드 끝 - {Floor}층, 마석 +{cleared * StonesPerFloor}");
            UnityEngine.SceneManagement.SceneManager.LoadScene(toTitle ? "Title" : "Lobby");
        }

        /// <summary>판이 끝났을 때 보여 줄 결과 문구.</summary>
        public static string ResultText()
        {
            var cleared = Floor - 1;
            var record = Floor > Best ? Loc.T("  <color=#FFD24A>최고 기록!</color>") : "";
            return Loc.F("무한 모드 {0}층에서 쓰러졌다{1}\n돌파한 층 {2} · 마석 +{3}\n[Enter] 로비로", Floor, record, cleared, cleared * StonesPerFloor);
        }

        /// <summary>이번 층 보스(1~10층 보스 중 하나, 바로 앞 층 보스는 빼고).</summary>
        public static int RollBoss()
        {
            int boss;
            do
                boss = Rng.Next(1, StageProgress.MaxStage + 1);
            while (boss == _lastBoss);
            _lastBoss = boss;
            return boss;
        }

        /// <summary>보스를 잡았다 - 다음 층으로(임시 슬롯의 층도 올린다).</summary>
        public static void AdvanceFloor()
        {
            Floor++;
            StageProgress.SelectStage(ContentStage); // 층이 바뀌면 퍼즐 굴린 방·오류방 같은 층 기록도 새로(10층 위로는 같은 층이라 아래에서 비운다)
            if (Floor > StageProgress.MaxStage)
                StageProgress.ResetStageRecordsForEndless();
        }

        // ---- 장비 파밍 ----

        /// <summary>층에 따른 장비 등급 - 층이 오를수록 높은 등급이 나온다(보스면 한 단계 위).</summary>
        private static ItemGrade RollGrade(bool boss)
        {
            var top = Mathf.Clamp((Floor + 1) / 2 + (boss ? 1 : 0), 0, (int)ItemGrade.Eternal);
            var low = Mathf.Max(0, top - 2);
            return (ItemGrade)Rng.Next(low, top + 1);
        }

        /// <summary>장비 하나를 떨군다 - 지금 것보다 좋으면 바로 끼우고, 아니면 그 슬롯 강화 경험치로. 결과 문구(안 떨어졌으면 null).</summary>
        public static string TryDropEquipment(PlayerActor player, bool boss)
        {
            if (!Active || (!boss && Rng.NextDouble() >= RoomEquipChance + EndlessBoons.EquipChanceBonus))
                return null;
            var slot = (ItemSlot)Rng.Next(3);
            var grade = RollGrade(boss);
            if (EndlessBoons.GradeUp(Rng) && grade < ItemGrade.Eternal)
                grade++; // 유물 "수집가의 가방"
            var name = EquipmentData.Colorize(grade, EquipmentData.DisplayName(slot, grade));
            var equipped = false;
            RunProgress.ApplyPermanentChange(player.Stats, () => equipped = EquipmentWallet.TryEquipIfBetter(slot, grade));
            if (equipped)
                return Loc.F("장비 획득: {0} (장착)", name);
            var levels = 0;
            RunProgress.ApplyPermanentChange(player.Stats, () => levels = EquipmentEnhance.AddExp(slot, grade, out _));
            return levels > 0 ? Loc.F("장비 획득: {0} → 강화 +{1}", name, levels) : Loc.F("장비 획득: {0} → 강화 경험치", name);
        }

        // ---- 유물 ----

        /// <summary>유물 후보 - 보스면 그 보스 전용 유물 1 + 일반 2, 방이면 일반 3. 줄 게 없으면 null.</summary>
        public static List<RelicType> MakeRelicOffer(int bossStage)
        {
            var offer = new List<RelicType>();
            if (bossStage > 0 && !Relics.Has(Relics.BossRelic(bossStage)))
                offer.Add(Relics.BossRelic(bossStage));
            // 무한 모드 전용 유물을 하나는 꼭 넣고(남아 있으면), 나머지는 본편 일반 유물과 섞어서
            var candidates = System.Enum.GetValues(typeof(RelicType)).Cast<RelicType>()
                .Where(r => !Relics.IsBossRelic(r) && !Relics.IsHiddenRelic(r) && !Relics.Has(r)).OrderBy(_ => Rng.Next()).ToList();
            var endlessOne = candidates.FirstOrDefault(Relics.IsEndlessRelic);
            if (Relics.IsEndlessRelic(endlessOne) && !Relics.Has(endlessOne))
            {
                offer.Add(endlessOne);
                candidates.Remove(endlessOne);
            }
            foreach (var r in candidates)
            {
                if (offer.Count >= Relics.OfferCount)
                    break;
                offer.Add(r);
            }
            return offer.Count > 0 ? offer : null;
        }

        /// <summary>방을 비웠을 때 유물 고르기를 띄울지.</summary>
        public static bool RollRoomRelic() => Active && Rng.NextDouble() < RoomRelicChance + EndlessBoons.RelicChanceBonus;

        // ---- 특성 ----

        /// <summary>보스 보상 특성 후보 - 아직 안 배운 칸 중 바로 배울 수 있는 칸(갈래 첫 칸이거나 앞 칸을 배운 칸)에서 3개.
        /// 본편과 달리 갈래 제한(전투 하나·생활 하나)도 포인트도 없다. 대표 칸은 2개까지.</summary>
        public static List<UpgradeOption> MakeTraitOffer()
        {
            var signatures = Traits.All.Count(d => d.Tier == Traits.SignatureTier && Traits.Has(d.Type));
            var candidates = Traits.All.Where(d => !Traits.Has(d.Type)
                                                   && (d.Tier == 0 || Traits.Has(Traits.At(d.Branch, d.Tier - 1).Type))
                                                   && (d.Tier != Traits.SignatureTier || signatures < Traits.MaxSignatures))
                .OrderBy(_ => Rng.Next()).Take(3).ToList();
            var traitCards = candidates.Select(d => new UpgradeOption
            {
                Grade = d.Tier == Traits.SignatureTier ? UpgradeGrade.S : d.Tier >= 2 ? UpgradeGrade.A : UpgradeGrade.B,
                Title = Loc.F("특성 · {0} {1}", Traits.BranchName(d.Branch), d.Name),
                Description = d.Description,
                Apply = _ =>
                {
                    Traits.Set(d.Type, true);
                    Prefs.Save();
                },
            });
            // 본편 특성과 무한 전용 특성을 섞어 3장(12-04)
            return traitCards.Concat(EndlessBoons.PerkOptions()).OrderBy(_ => Rng.Next()).Take(3).ToList();
        }

        // ---- 레벨업 카드 - 손해 없이 ----

        private static readonly Dictionary<UpgradeOption, UpgradeOption> CleanCards = new Dictionary<UpgradeOption, UpgradeOption>();

        /// <summary>본편 카드의 "얻는 것 / 잃는 것"에서 잃는 쪽을 뺀 카드 - 설명은 " / " 앞까지, 적용한 뒤 줄어든 능력치는 원래대로 되돌린다.</summary>
        public static UpgradeOption Clean(UpgradeOption card)
        {
            if (CleanCards.TryGetValue(card, out var clean) && clean.Title == card.Title)
                return clean; // 언어를 바꾸면 카드가 새로 만들어져 제목이 달라진다 - 그땐 다시
            var cut = card.Description.IndexOf(" / ", System.StringComparison.Ordinal);
            clean = new UpgradeOption
            {
                Title = card.Title,
                Description = cut >= 0 ? card.Description.Substring(0, cut) : card.Description,
                Grade = card.Grade,
                Icon = card.Icon,
                IsAvailable = card.IsAvailable,
                CapProgress = card.CapProgress,
                WeightOverride = card.WeightOverride,
                Apply = s =>
                {
                    var before = Snapshot.Of(s);
                    card.Apply(s);
                    before.KeepGains(s);
                },
            };
            CleanCards[card] = clean;
            return clean;
        }

        private struct Snapshot
        {
            private float _baseAttack, _baseMaxHealth, _current, _crit, _reduction, _lifeSteal, _shield, _killHeal, _exp, _gold;

            public static Snapshot Of(CharacterStats s) => new Snapshot
            {
                _baseAttack = s.BaseAttack, _baseMaxHealth = s.BaseMaxHealth, _current = s.CurrentHealth, _crit = s.CriticalChanceRate,
                _reduction = s.DamageReductionRate, _lifeSteal = s.LifeStealRate, _shield = s.RoomShieldCardRate, _killHeal = s.KillHealRate,
                _exp = s.ExpBonusRate, _gold = s.GoldBonusRate,
            };

            /// <summary>줄어든 것만 되돌린다(늘어난 건 그대로).</summary>
            public void KeepGains(CharacterStats s)
            {
                s.BaseAttack = Mathf.Max(s.BaseAttack, _baseAttack);
                s.BaseMaxHealth = Mathf.Max(s.BaseMaxHealth, _baseMaxHealth);
                s.CurrentHealth = Mathf.Min(s.MaxHealth, Mathf.Max(s.CurrentHealth, _current));
                s.CriticalChanceRate = Mathf.Max(s.CriticalChanceRate, _crit);
                s.DamageReductionRate = Mathf.Max(s.DamageReductionRate, _reduction);
                s.LifeStealRate = Mathf.Max(s.LifeStealRate, _lifeSteal);
                s.RoomShieldCardRate = Mathf.Max(s.RoomShieldCardRate, _shield);
                s.KillHealRate = Mathf.Max(s.KillHealRate, _killHeal);
                s.ExpBonusRate = Mathf.Max(s.ExpBonusRate, _exp);
                s.GoldBonusRate = Mathf.Max(s.GoldBonusRate, _gold);
            }
        }
    }
}
