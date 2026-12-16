using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

namespace LoopRogue
{
    /// <summary>무한 모드 전용 스킬(12-04 사용자 "로그라이크 전용 스킬" - 두 칸, 보스 보상으로만, 8개 + 단계 강화).</summary>
    public enum EndlessSkill
    {
        ChainLightning, // 번개 사슬
        FlameRing,      // 화염 고리
        FrostNova,      // 서리 폭발
        HealingLight,   // 치유의 빛
        HolyShield,     // 성스러운 방패
        Execute,        // 처형
        Meteor,         // 유성 낙하
        BloodMist,      // 피의 안개
    }

    /// <summary>무한 모드 스킬 칸 Z·X(F는 NPC 대화, G는 퍼즐 포기라서). 판 동안만 - 메모리에만 둔다(EndlessBoons 특성과 같다).
    /// 몹을 고르는 건 전부 자동(가까운 몹·체력이 낮은 몹·체력이 많은 몹) - 방향 조준 없이 한 번 누르면 한 턴.</summary>
    public static class EndlessSkills
    {
        public const int SlotCount = 2;
        public const int MaxLevel = 3;

        private static readonly EndlessSkill?[] Slots = new EndlessSkill?[SlotCount];
        private static readonly int[] Levels = new int[SlotCount];
        private static readonly int[] Cooldowns = new int[SlotCount];

        /// <summary>다 찬 칸에 새 스킬을 고르면 어느 칸을 비울지 묻는다(ResolvePending).</summary>
        private static EndlessSkill? _pending;

        public static Key KeyFor(int slot) => slot == 0 ? Key.Z : Key.X;
        public static string KeyLabel(int slot) => slot == 0 ? "Z" : "X";

        public static EndlessSkill? At(int slot) => Endless.Active ? Slots[slot] : null;
        public static int LevelAt(int slot) => Levels[slot];
        public static int CooldownAt(int slot) => Cooldowns[slot];

        public static void ResetRun()
        {
            for (var i = 0; i < SlotCount; i++)
            {
                Slots[i] = null;
                Levels[i] = 0;
                Cooldowns[i] = 0;
            }
            _pending = null;
        }

        /// <summary>층(시도)을 시작하면 쿨타임을 비운다(대시·회전 베기와 같다).</summary>
        public static void ResetCooldowns()
        {
            for (var i = 0; i < SlotCount; i++)
                Cooldowns[i] = 0;
        }

        /// <summary>PlayerActor.BeginAction - 행동 한 번마다 1턴.</summary>
        public static void Tick()
        {
            for (var i = 0; i < SlotCount; i++)
                if (Cooldowns[i] > 0)
                    Cooldowns[i]--;
        }

        // ---- 수치(단계 1~3) ----
        private static readonly float[] ChainRate = { 1.1f, 1.4f, 1.7f };
        private static readonly int[] ChainCount = { 3, 4, 5 };
        private static readonly float[] FlameRate = { 0.9f, 1.2f, 1.5f };
        private static readonly float[] FrostRate = { 0.5f, 0.7f, 0.9f };
        private static readonly int[] FrostStun = { 2, 2, 3 };
        private static readonly float[] HealRate = { 0.25f, 0.35f, 0.45f };
        private static readonly float[] ShieldRate = { 0.25f, 0.35f, 0.45f };
        private static readonly float[] ExecuteRate = { 3f, 4f, 5f };
        private static readonly float[] MeteorRate = { 2f, 2.6f, 3.2f };
        private static readonly float[] MistRate = { 0.8f, 1f, 1.2f };
        private static readonly float[] MistHeal = { 0.3f, 0.4f, 0.5f };
        private const int ChainRange = 5;
        private const int ChainJump = 3;
        private const int AreaRadius = 2;
        private const int MeteorRange = 6;

        private static int BaseCooldown(EndlessSkill skill) => skill switch
        {
            EndlessSkill.ChainLightning => 5,
            EndlessSkill.FlameRing => 6,
            EndlessSkill.FrostNova => 9,
            EndlessSkill.HealingLight => 10,
            EndlessSkill.HolyShield => 9,
            EndlessSkill.Execute => 6,
            EndlessSkill.Meteor => 9,
            EndlessSkill.BloodMist => 7,
            _ => 8,
        };

        /// <summary>3단계는 쿨타임 1턴 짧다.</summary>
        public static int Cooldown(EndlessSkill skill, int level) => BaseCooldown(skill) - (level >= MaxLevel ? 1 : 0);

        public static string Name(EndlessSkill skill) => skill switch
        {
            EndlessSkill.ChainLightning => Loc.T("번개 사슬"),
            EndlessSkill.FlameRing => Loc.T("화염 고리"),
            EndlessSkill.FrostNova => Loc.T("서리 폭발"),
            EndlessSkill.HealingLight => Loc.T("치유의 빛"),
            EndlessSkill.HolyShield => Loc.T("성스러운 방패"),
            EndlessSkill.Execute => Loc.T("처형"),
            EndlessSkill.Meteor => Loc.T("유성 낙하"),
            EndlessSkill.BloodMist => Loc.T("피의 안개"),
            _ => skill.ToString(),
        };

        public static string Description(EndlessSkill skill, int level)
        {
            var i = Mathf.Clamp(level, 1, MaxLevel) - 1;
            var body = skill switch
            {
                EndlessSkill.ChainLightning => Loc.F("가장 가까운 몹부터 {0}마리에게 번개가 튕기며 공격력 {1:0}% 피해", ChainCount[i], ChainRate[i] * 100f),
                EndlessSkill.FlameRing => Loc.F("주변 2칸 안의 몹 모두에게 공격력 {0:0}% 피해", FlameRate[i] * 100f),
                EndlessSkill.FrostNova => Loc.F("주변 2칸 안의 몹에게 공격력 {0:0}% 피해 + {1}턴 기절", FrostRate[i] * 100f, FrostStun[i]),
                EndlessSkill.HealingLight => Loc.F("체력을 최대체력의 {0:0}% 회복", HealRate[i] * 100f),
                EndlessSkill.HolyShield => Loc.F("최대체력 {0:0}% 보호막", ShieldRate[i] * 100f),
                EndlessSkill.Execute => Loc.F("붙어 있는 몹 중 체력 비율이 가장 낮은 몹에게 공격력 {0:0}% 피해", ExecuteRate[i] * 100f),
                EndlessSkill.Meteor => Loc.F("6칸 안에서 체력이 가장 많은 몹 자리 3x3에 공격력 {0:0}% 피해", MeteorRate[i] * 100f),
                EndlessSkill.BloodMist => Loc.F("주변 2칸 안의 몹에게 공격력 {0:0}% 피해, 준 피해의 {1:0}%만큼 회복", MistRate[i] * 100f, MistHeal[i] * 100f),
                _ => "",
            };
            return body + " " + Loc.F("(쿨타임 {0}턴)", Cooldown(skill, level));
        }

        private static string LevelTag(int level) => level <= 1 ? "" : $" +{level - 1}";

        // ---- 쓰기 ----

        /// <summary>Z·X를 눌렀다. 쓸 수 없으면 안내만(턴 안 씀).</summary>
        public static void TryUse(PlayerActor player, RoomController room, int slot)
        {
            var skill = At(slot);
            if (!skill.HasValue)
            {
                room.ShowMessage(Loc.F("{0} 칸이 비어 있다 - 보스를 잡으면 스킬을 배울 수 있다", KeyLabel(slot)));
                return;
            }
            if (Cooldowns[slot] > 0)
            {
                room.ShowMessage(Loc.F("{0}은(는) {1}턴 뒤에 쓸 수 있다", Name(skill.Value), Cooldowns[slot]));
                return;
            }
            var i = Levels[slot] - 1;
            var pos = player.GridPos;
            List<EnemyActor> targets;
            switch (skill.Value)
            {
                case EndlessSkill.ChainLightning:
                    targets = ChainTargets(room, pos, ChainCount[i]);
                    break;
                case EndlessSkill.FlameRing:
                case EndlessSkill.FrostNova:
                case EndlessSkill.BloodMist:
                    targets = room.EnemiesWithin(pos, AreaRadius);
                    break;
                case EndlessSkill.Execute:
                    targets = room.EnemiesWithin(pos, 1).OrderBy(e => e.Stats.CurrentHealth / Mathf.Max(1f, e.Stats.MaxHealth)).Take(1).ToList();
                    break;
                case EndlessSkill.Meteor:
                    var center = room.EnemiesWithin(pos, MeteorRange).OrderByDescending(e => e.Stats.CurrentHealth).FirstOrDefault();
                    targets = center == null ? new List<EnemyActor>() : room.EnemiesWithin(center.GridPos, 1);
                    break;
                default:
                    targets = null; // 몹 없이 쓰는 스킬
                    break;
            }
            if (targets != null && targets.Count == 0)
            {
                room.ShowMessage(Loc.T("닿는 곳에 적이 없다"));
                return;
            }

            player.BeginSkillAction();
            Cooldowns[slot] = Cooldown(skill.Value, Levels[slot]);
            PlayLog.Act("무한스킬 " + skill.Value);
            DamagePopup.SpawnText(player.transform.position + Vector3.up * 0.6f, Name(skill.Value), SkillColor(skill.Value));
            var s = player.Stats;
            switch (skill.Value)
            {
                case EndlessSkill.HealingLight:
                    s.Heal(s.MaxHealth * HealRate[i]);
                    HitFeedback.OnHeal(player);
                    break;
                case EndlessSkill.HolyShield:
                    s.Shield += s.MaxHealth * ShieldRate[i];
                    break;
                default:
                    if (Strike(player, skill.Value, targets, i))
                        return; // 방이 넘어갔다 - 턴 마무리는 새 방이
                    break;
            }
            player.EndSkillTurn();
        }

        /// <summary>대상들을 친다(보스는 맨 뒤 - 회전 베기와 같은 이유). 방이 넘어갔으면 true.</summary>
        private static bool Strike(PlayerActor player, EndlessSkill skill, List<EnemyActor> targets, int i)
        {
            var rate = skill switch
            {
                EndlessSkill.ChainLightning => ChainRate[i],
                EndlessSkill.FlameRing => FlameRate[i],
                EndlessSkill.FrostNova => FrostRate[i],
                EndlessSkill.Execute => ExecuteRate[i],
                EndlessSkill.Meteor => MeteorRate[i],
                EndlessSkill.BloodMist => MistRate[i],
                _ => 1f,
            };
            foreach (var enemy in targets.OrderBy(e => e.IsBoss))
            {
                if (enemy == null || enemy.Stats.IsDead)
                    continue;
                var before = enemy.Stats.CurrentHealth;
                if (skill == EndlessSkill.FrostNova)
                    enemy.Stun(FrostStun[i]);
                var roomChanged = player.SkillStrike(enemy, rate);
                if (skill == EndlessSkill.BloodMist)
                    player.Stats.Heal(Mathf.Max(0f, before - (enemy != null ? Mathf.Max(0f, enemy.Stats.CurrentHealth) : 0f)) * MistHeal[i]);
                if (roomChanged)
                    return true;
            }
            return false;
        }

        /// <summary>번개 사슬 - 가장 가까운 몹(ChainRange 안)에서 시작해, 마지막으로 맞은 몹에서 ChainJump칸 안의 가장 가까운 새 몹으로.</summary>
        private static List<EnemyActor> ChainTargets(RoomController room, Vector2Int from, int count)
        {
            var chain = new List<EnemyActor>();
            var pool = room.EnemiesWithin(from, ChainRange);
            var at = from;
            var range = ChainRange;
            while (chain.Count < count)
            {
                var next = pool.Where(e => !chain.Contains(e) && GridMap.FootprintChebyshev(e, at) <= range)
                    .OrderBy(e => GridMap.FootprintChebyshev(e, at)).FirstOrDefault();
                if (next == null)
                    break;
                chain.Add(next);
                at = next.GridPos;
                range = ChainJump;
                pool = room.EnemiesWithin(at, ChainJump);
            }
            return chain;
        }

        private static Color SkillColor(EndlessSkill skill) => skill switch
        {
            EndlessSkill.ChainLightning => new Color(0.75f, 0.85f, 1f),
            EndlessSkill.FlameRing => new Color(1f, 0.6f, 0.25f),
            EndlessSkill.FrostNova => new Color(0.6f, 0.9f, 1f),
            EndlessSkill.HealingLight => new Color(0.6f, 1f, 0.6f),
            EndlessSkill.HolyShield => new Color(1f, 0.95f, 0.6f),
            EndlessSkill.Execute => new Color(0.9f, 0.3f, 0.3f),
            EndlessSkill.Meteor => new Color(1f, 0.45f, 0.2f),
            EndlessSkill.BloodMist => new Color(0.85f, 0.2f, 0.35f),
            _ => Color.white,
        };

        // ---- 배우기(보스 보상) ----

        /// <summary>보스 보상 스킬 카드 3장 - 가진 스킬 강화(최대 단계 전) + 안 가진 스킬.</summary>
        public static List<UpgradeOption> MakeOffer(System.Random rng)
        {
            var cards = new List<UpgradeOption>();
            foreach (EndlessSkill skill in Enum.GetValues(typeof(EndlessSkill)))
            {
                var sk = skill;
                var slot = Array.IndexOf(Slots, sk);
                if (slot >= 0 && Levels[slot] >= MaxLevel)
                    continue;
                var level = slot >= 0 ? Levels[slot] + 1 : 1;
                cards.Add(new UpgradeOption
                {
                    Grade = level >= MaxLevel ? UpgradeGrade.S : level == 2 ? UpgradeGrade.A : UpgradeGrade.B,
                    Icon = $"EndlessSkill_{sk}",
                    Title = slot >= 0 ? Loc.F("스킬 강화 · {0}{1}", Name(sk), LevelTag(level)) : Loc.F("새 스킬 · {0}", Name(sk)),
                    Description = Description(sk, level),
                    Apply = _ => Learn(sk),
                });
            }
            return cards.OrderBy(_ => rng.Next()).Take(3).ToList();
        }

        private static void Learn(EndlessSkill skill)
        {
            var slot = Array.IndexOf(Slots, skill);
            if (slot >= 0)
            {
                Levels[slot] = Mathf.Min(MaxLevel, Levels[slot] + 1);
                return;
            }
            var empty = Array.IndexOf(Slots, null);
            if (empty >= 0)
            {
                Slots[empty] = skill;
                Levels[empty] = 1;
                Cooldowns[empty] = 0;
                return;
            }
            _pending = skill; // 칸이 다 찼다 - 카드 창이 닫힌 뒤 어느 칸을 비울지 묻는다
        }

        /// <summary>새 스킬을 골랐는데 칸이 다 찼으면 바꿀 칸을 카드로 묻고(Esc로 닫히지 않게 대화창 대신 카드), 아니면 바로 then.</summary>
        public static void ResolvePending(LevelSystem levels, Action then)
        {
            if (!_pending.HasValue)
            {
                then();
                return;
            }
            var skill = _pending.Value;
            _pending = null;
            var cards = new List<UpgradeOption>();
            for (var i = 0; i < SlotCount; i++)
            {
                var slot = i;
                cards.Add(new UpgradeOption
                {
                    Grade = UpgradeGrade.B,
                    Icon = $"EndlessSkill_{skill}",
                    Title = Loc.F("[{0}] {1}{2} 버리고 {3}", KeyLabel(slot), Name(Slots[slot].Value), LevelTag(Levels[slot]), Name(skill)),
                    Description = Description(skill, 1),
                    Apply = _ =>
                    {
                        Slots[slot] = skill;
                        Levels[slot] = 1;
                        Cooldowns[slot] = 0;
                    },
                });
            }
            cards.Add(new UpgradeOption
            {
                Grade = UpgradeGrade.C,
                Title = Loc.F("{0} 배우지 않기", Name(skill)),
                Description = Loc.T("지금 스킬을 그대로 둔다"),
                Apply = _ => { },
            });
            levels.PresentCustomChoices(cards, then);
        }

        /// <summary>HUD 칸 그림·이름.</summary>
        public static Sprite Icon(EndlessSkill skill) => PixelUi.Icon($"Skill_Endless_{skill}");

        public static string SlotLabel(int slot)
        {
            var skill = At(slot);
            return skill.HasValue ? Name(skill.Value) + LevelTag(Levels[slot]) : Loc.T("빈 칸");
        }
    }
}
