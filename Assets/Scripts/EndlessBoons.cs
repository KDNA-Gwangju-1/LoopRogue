using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace LoopRogue
{
    /// <summary>무한 모드 전용 특성(12-04 사용자 "로그라이크 전용 특성이나 유물 추가, 많아도 괜찮아").
    /// 보스를 잡으면 본편 특성과 섞여 카드로 나온다. 이번 판에만 유지(메모리에만 - 판이 끝나면 사라진다).</summary>
    public enum EndlessPerk
    {
        Tempered,      // 단련 - 공격력 +8%
        Sturdy,        // 강건 - 최대체력 +15%
        QuickHands,    // 재빠른 발 - 대시 쿨타임 -1
        Vampiric,      // 흡혈 본능 - 흡혈 +5%p
        Bulwark,       // 철벽 - 받는 피해 감소 +5%p
        KeenEye,       // 매의 눈 - 치명타 +8%p
        TreasureSense, // 보물 감각 - 장비 확률 +15%p
        RelicSense,    // 유물 감각 - 방 유물 확률 +8%p
        Breather,      // 한숨 돌리기 - 방 클리어 회복 +10%
        Duelist,       // 결투가 - 보스 피해 +15%
        Growth,        // 성장 - 경험치 +20%
        Aegis,         // 수호막 - 방마다 보호막 8%
    }

    /// <summary>무한 모드 전용 유물·특성 효과 - 본편 코드엔 이 클래스 함수 한 줄씩만 끼운다. 무한 모드가 아니면 전부 효과 없음(1배·0).</summary>
    public static class EndlessBoons
    {
        // ---- 유물 수치 ----
        public const float HourglassAttackPerFloor = 0.04f;
        public const float GiantHeartHealthPerFloor = 0.06f;
        public const float CollectorEquipChance = 0.25f;
        public const float CollectorGradeUpChance = 0.3f;
        public const float CompassRelicChance = 0.13f;
        public const float BloodCrownAttackPerKill = 0.003f;
        public const float BossSlayerDamage = 1.25f;
        public const float GlassCannonDealt = 1.4f;
        public const float GlassCannonTaken = 1.2f;
        public const float TurtleTaken = 0.88f;
        public const float TurtleShieldRate = 0.1f;
        public const float FeverPerKill = 0.06f;
        public const int FeverMaxStacks = 8;
        public const float ToastHealRate = 0.2f;
        public const float ScholarExp = 0.3f;
        public const float CloverCrit = 0.1f;
        public const float SiphonHealth = 0.1f;
        public const float SiphonAttack = 0.05f;
        public const float SecondHeartHealRate = 0.5f;
        public const float GuillotineThreshold = 0.2f;

        // ---- 특성 수치 ----
        private const float PerkEquipChance = 0.15f;
        private const float PerkRelicChance = 0.08f;
        private const float PerkRoomHeal = 0.1f;
        private const float PerkBossDamage = 1.15f;
        private const float PerkShieldRate = 0.08f;

        private static readonly HashSet<EndlessPerk> Perks = new HashSet<EndlessPerk>();
        private static int _feverStacks;

        private static bool Relic(RelicType type) => Endless.Active && Relics.Has(type);

        public static bool HasPerk(EndlessPerk perk) => Endless.Active && Perks.Contains(perk);

        /// <summary>새 판 - 특성을 비운다(Endless.Begin).</summary>
        public static void ResetRun()
        {
            Perks.Clear();
            _feverStacks = 0;
        }

        // ---- 특성 카드 ----

        private static (string Name, string Description, UpgradeGrade Grade, System.Action<CharacterStats> Apply) PerkInfo(EndlessPerk perk) => perk switch
        {
            EndlessPerk.Tempered => (Loc.T("단련"), Loc.T("공격력(성장분) +8%"), UpgradeGrade.B, s => s.BaseAttack *= 1.08f),
            EndlessPerk.Sturdy => (Loc.T("강건"), Loc.T("최대체력(성장분) +15%, 그만큼 회복"), UpgradeGrade.B, s =>
            {
                var before = s.MaxHealth;
                s.BaseMaxHealth *= 1.15f;
                s.Heal(s.MaxHealth - before);
            }),
            EndlessPerk.QuickHands => (Loc.T("재빠른 발"), Loc.T("대시 쿨타임 -1턴"), UpgradeGrade.A, null),
            EndlessPerk.Vampiric => (Loc.T("흡혈 본능"), Loc.T("흡혈 +5%p"), UpgradeGrade.B, s => s.LifeStealRate += 0.05f),
            EndlessPerk.Bulwark => (Loc.T("철벽"), Loc.T("받는 피해 감소 +5%p"), UpgradeGrade.B, s => s.DamageReductionRate += 0.05f),
            EndlessPerk.KeenEye => (Loc.T("매의 눈"), Loc.T("치명타 확률 +8%p"), UpgradeGrade.B, s => s.CriticalChanceRate += 0.08f),
            EndlessPerk.TreasureSense => (Loc.T("보물 감각"), Loc.T("방을 비울 때 장비가 떨어질 확률 +15%p"), UpgradeGrade.B, null),
            EndlessPerk.RelicSense => (Loc.T("유물 감각"), Loc.T("방을 비울 때 유물 고르기 확률 +8%p"), UpgradeGrade.A, null),
            EndlessPerk.Breather => (Loc.T("한숨 돌리기"), Loc.T("방을 비우면 최대체력 10% 추가 회복"), UpgradeGrade.B, null),
            EndlessPerk.Duelist => (Loc.T("결투가"), Loc.T("보스에게 주는 피해 +15%"), UpgradeGrade.A, null),
            EndlessPerk.Growth => (Loc.T("성장"), Loc.T("경험치 +20%"), UpgradeGrade.B, s => s.ExpBonusRate += 0.2f),
            EndlessPerk.Aegis => (Loc.T("수호막"), Loc.T("방에 들어갈 때마다 최대체력 8% 보호막"), UpgradeGrade.A, null),
            _ => (perk.ToString(), "", UpgradeGrade.C, null),
        };

        /// <summary>아직 안 고른 무한 특성 카드.</summary>
        public static List<UpgradeOption> PerkOptions()
        {
            var list = new List<UpgradeOption>();
            foreach (EndlessPerk perk in System.Enum.GetValues(typeof(EndlessPerk)))
            {
                if (Perks.Contains(perk))
                    continue;
                var p = perk;
                var info = PerkInfo(p);
                list.Add(new UpgradeOption
                {
                    Grade = info.Grade,
                    Icon = $"Endless_{p}",
                    Title = Loc.F("무한 특성 · {0}", info.Name),
                    Description = info.Description,
                    Apply = s =>
                    {
                        Perks.Add(p);
                        info.Apply?.Invoke(s);
                    },
                });
            }
            return list;
        }

        // ---- 훅 ----

        /// <summary>PlayerActor 피해 계산 끝 - 무한 유물·특성 배율. 단두대는 체력이 낮은 일반 몹을 그 자리에서 끝낸다.</summary>
        public static float AdjustDamageDealt(EnemyActor enemy, float damage)
        {
            if (!Endless.Active)
                return damage;
            var m = 1f;
            if (enemy.IsBoss)
            {
                if (Relic(RelicType.BossSlayer)) m *= Mark(RelicType.BossSlayer, BossSlayerDamage);
                if (HasPerk(EndlessPerk.Duelist)) m *= PerkBossDamage;
            }
            if (Relic(RelicType.GlassCannon)) m *= Mark(RelicType.GlassCannon, GlassCannonDealt);
            if (Relic(RelicType.BattleFever) && _feverStacks > 0) m *= Mark(RelicType.BattleFever, 1f + _feverStacks * FeverPerKill);
            damage *= m;
            if (Relic(RelicType.Guillotine) && !enemy.IsBoss && enemy.Stats.CurrentHealth <= enemy.Stats.MaxHealth * GuillotineThreshold)
                damage = Mathf.Max(damage, Mark(RelicType.Guillotine, enemy.Stats.CurrentHealth + 1f));
            return damage;
        }

        /// <summary>CharacterStats.TakeIncomingDamage - 플레이어가 받는 피해 배율.</summary>
        public static float DamageTakenMultiplier
        {
            get
            {
                if (!Endless.Active)
                    return 1f;
                var m = 1f;
                if (Relic(RelicType.GlassCannon)) m *= GlassCannonTaken;
                if (Relic(RelicType.TurtleShell)) m *= Mark(RelicType.TurtleShell, TurtleTaken);
                return m;
            }
        }

        /// <summary>대시 쿨타임 감소(특성 "재빠른 발").</summary>
        public static int DashCooldownCut => HasPerk(EndlessPerk.QuickHands) ? 1 : 0;

        /// <summary>방에 들어갔다 - 보호막(거북 등딱지·수호막), 전투의 열기 초기화.</summary>
        public static void OnRoomEntered(PlayerActor player)
        {
            _feverStacks = 0;
            if (!Endless.Active)
                return;
            var rate = (Relic(RelicType.TurtleShell) ? TurtleShieldRate : 0f) + (HasPerk(EndlessPerk.Aegis) ? PerkShieldRate : 0f);
            if (rate > 0f)
                player.Stats.Shield += player.Stats.MaxHealth * rate;
        }

        /// <summary>몹을 잡았다(졸개·분열 조각 제외는 호출부가 아니라 여기서 NoReward로).</summary>
        public static void OnKill(PlayerActor player, EnemyActor enemy)
        {
            if (!Endless.Active || enemy.NoReward)
                return;
            if (Relic(RelicType.BattleFever) && _feverStacks < FeverMaxStacks)
                _feverStacks++;
            if (Relic(RelicType.BloodCrown))
            {
                Relics.Mark(RelicType.BloodCrown);
                player.Stats.BaseAttack *= 1f + BloodCrownAttackPerKill;
            }
        }

        /// <summary>일반 방을 비웠다 - 추가 회복.</summary>
        public static void OnRoomCleared(PlayerActor player)
        {
            var heal = (Relic(RelicType.VictoryToast) ? Mark(RelicType.VictoryToast, ToastHealRate) : 0f) + (HasPerk(EndlessPerk.Breather) ? PerkRoomHeal : 0f);
            if (heal <= 0f)
                return;
            player.Stats.Heal(player.Stats.MaxHealth * heal);
            HitFeedback.OnHeal(player);
        }

        /// <summary>보스를 잡았다 - 영혼 흡수기.</summary>
        public static void OnBossKilled(PlayerActor player)
        {
            if (!Relic(RelicType.SoulSiphon))
                return;
            Relics.Mark(RelicType.SoulSiphon);
            var s = player.Stats;
            var before = s.MaxHealth;
            s.BaseMaxHealth *= 1f + SiphonHealth;
            s.Heal(s.MaxHealth - before);
            s.BaseAttack *= 1f + SiphonAttack;
        }

        /// <summary>층을 돌파했다 - 무한의 모래시계·거인의 심장.</summary>
        public static void OnFloorCleared(PlayerActor player)
        {
            var s = player.Stats;
            if (Relic(RelicType.EndlessHourglass))
            {
                Relics.Mark(RelicType.EndlessHourglass);
                s.BaseAttack *= 1f + HourglassAttackPerFloor;
            }
            if (Relic(RelicType.GiantHeart))
            {
                Relics.Mark(RelicType.GiantHeart);
                s.BaseMaxHealth *= 1f + GiantHeartHealthPerFloor;
            }
        }

        /// <summary>층(=시도)마다 두 번째 심장 부활을 다시 채운다.</summary>
        public static bool SecondHeartReady => Relic(RelicType.SecondHeart);

        /// <summary>얻는 순간 한 번만 바뀌는 유물(학자의 깃펜·네잎클로버) - Relics.Acquire가 부른다.</summary>
        public static void OnRelicAcquired(RelicType type, CharacterStats stats)
        {
            if (type == RelicType.ScholarQuill)
                stats.ExpBonusRate += ScholarExp;
            else if (type == RelicType.LuckyClover)
                stats.CriticalChanceRate += CloverCrit;
        }

        public static float EquipChanceBonus => (Relic(RelicType.CollectorBag) ? CollectorEquipChance : 0f) + (HasPerk(EndlessPerk.TreasureSense) ? PerkEquipChance : 0f);
        public static bool GradeUp(System.Random rng) => Relic(RelicType.CollectorBag) && rng.NextDouble() < CollectorGradeUpChance;
        public static float RelicChanceBonus => (Relic(RelicType.RelicCompass) ? CompassRelicChance : 0f) + (HasPerk(EndlessPerk.RelicSense) ? PerkRelicChance : 0f);

        private static float Mark(RelicType type, float value)
        {
            Relics.Mark(type);
            return value;
        }
    }
}
