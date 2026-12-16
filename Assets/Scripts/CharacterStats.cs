using UnityEngine;

namespace LoopRogue
{
    /// <summary>플레이어/적 공통 전투 수치 - HP/공격력만 있는 최소 구성(턴제라 이동속도 개념 자체가
    /// 없다, "1턴에 1칸"이 곧 이동속도).</summary>
    public class CharacterStats
    {
        /// <summary>치명타 기본 배율 150%. 치명타 확률은 100%에서 멈추고, 넘친 확률은 버리지 않고 배율로
        /// 바꾼다 - 초과 1%p당 치명타 피해 +0.5%p(예: 확률 140% → 확정 치명타, 배율 150%+20% = 170%).</summary>
        public const float BaseCriticalDamageMultiplier = 1.5f;
        public const float MaxCriticalChance = 1f;
        public const float ExcessCriticalToDamage = 0.5f;

        public float EffectiveCriticalChance => Mathf.Clamp(CriticalChanceRate, 0f, MaxCriticalChance);
        public float CriticalDamageMultiplier =>
            BaseCriticalDamageMultiplier + Mathf.Max(0f, CriticalChanceRate - MaxCriticalChance) * ExcessCriticalToDamage;

        private static readonly System.Random Rng = new System.Random();

        /// <summary>최대체력/공격력 = 성장 몫(Base: 기본 + 레벨업 카드) + 고정 몫(Fixed: 장비 + 영약). 레벨업 카드의
        /// %증감은 성장 몫에만 걸린다 - 예전엔 합계에 곱해서 장비/영약으로 얻은 스탯까지 카드 손해로 깎였고, 같은 장비도
        /// 카드보다 먼저 샀는지 나중에 샀는지에 따라 실제로 오르는 양이 달랐다. 몹은 고정 몫이 항상 0.</summary>
        public float BaseMaxHealth;
        public float FixedMaxHealth;
        public float BaseAttack;
        public float FixedAttack;
        public float MaxHealth => BaseMaxHealth + FixedMaxHealth;
        public float AttackPower => BaseAttack + FixedAttack;
        public float CurrentHealth;

        /// <summary>0~1 확률 - 기본 0(치명타 없음), 치명타 영약/레벨업 카드로 오른다.</summary>
        public float CriticalChanceRate;

        // ---- 레벨업 카드 전용 스탯(몹은 전부 0이라 영향 없음) ----
        /// <summary>받는 피해 감소 비율 - 음수면 오히려 더 받는다(도박 카드). 적용 시 ±MaxDamageReduction(30%)으로 제한.</summary>
        public const float MaxDamageReduction = 0.3f;
        /// <summary>누적값도 -MaxDamageReduction 아래로는 안 내려간다(10-25 사용자) - 예전엔 카드 대가가 -37%처럼 계속 쌓여서 받는 피해가 +30%에 붙은 채
        /// 방어 카드(+2%)를 먹어도 그대로였다. 이제 대가가 상한에 닿은 뒤 방어 카드를 먹으면 바로 줄어든다(저장값도 불러올 때 잘림).</summary>
        public float DamageReductionRate
        {
            get => _damageReductionRate;
            set => _damageReductionRate = Mathf.Max(-MaxDamageReduction, value);
        }
        private float _damageReductionRate;
        public float LifeStealRate;    // 준 피해 대비 회복 비율
        /// <summary>흡혈 상한(사용자 결정 50%) - 봇 100판에서 흡혈 카드가 판당 중앙 11장(88%), 최대 20장(160%)까지 쌓였다.
        /// 상한에 닿으면 흡혈 카드는 더 이상 안 나온다(LevelSystem). 상한 도입 전 저장된 판도 적용은 이 값까지만.</summary>
        public const float MaxLifeSteal = 0.5f;
        public float EffectiveLifeSteal => Mathf.Clamp(LifeStealRate, 0f, Relics.LifeStealCap); // 유물 "피의 계약서"이면 70%
        /// <summary>수호막 카드 - 방에 들어갈 때마다 최대체력 대비 이만큼 보호막(PlayerActor.OnRoomEntered, 갑옷 보호막에 더함).
        /// 10-14에 "재생"(매 턴 1.5% 회복)을 대신함 - 대기만 해도 차서 "공짜 회복이 사기"라는 테스트 피드백.</summary>
        public float RoomShieldCardRate;
        public const float MaxRoomShieldCard = 0.5f;
        public float KillHealRate;     // 적 처치 시 최대체력 대비 회복 비율
        /// <summary>처치 회복 상한(10-23 사용자 36% = 카드 3장) - 상한에 닿으면 카드가 더 안 나온다. 이미 넘긴 저장도 적용은 이 값까지만.</summary>
        public const float MaxKillHeal = 0.36f;
        public float EffectiveKillHeal => Mathf.Clamp(KillHealRate, 0f, MaxKillHeal);
        public float ExpBonusRate;     // 획득 경험치 +%
        public float GoldBonusRate;    // 획득 골드 +%

        /// <summary>골드/경험치 보너스는 카드 손해로 마이너스까지 갈 수 있어서 실제 적용은 이 하한으로 자른다.</summary>
        public const float MinBonusRate = -0.5f;
        public float EffectiveExpBonus => Mathf.Max(MinBonusRate, ExpBonusRate);
        /// <summary>레벨업 카드로 쌓는 골드 보너스 상한(10-23 사용자 - 테스터가 "수집"·"황금 욕심"을 몰아 +200%로 영약 파밍을 너무 빨리 끝냄).
        /// 반지 "행운"·유물 "저주받은 금화"·칭호·저주 계약은 따로 더해진다(RoomController.GoldBonus). 이미 넘긴 저장도 여기서 잘린다.</summary>
        public const float MaxGoldBonusCard = 1f;
        public float EffectiveGoldBonus => Mathf.Clamp(GoldBonusRate, MinBonusRate, MaxGoldBonusCard);

        public CharacterStats(float maxHealth, float attackPower)
        {
            BaseMaxHealth = maxHealth;
            BaseAttack = attackPower;
            CurrentHealth = maxHealth;
        }

        public bool IsDead => CurrentHealth <= 0f;

        /// <summary>실제로 깎인 체력 - 거울 가면 기사가 "거울 깨기" 누적 피해를 세는 데 쓴다.</summary>
        public System.Action<float> OnDamaged;

        /// <summary>체력이 이 아래로는 안 깎인다(이미 아래면 그대로) - 10층 거울 가면 기사가 기믹 단계를 건너뛰고 쓰러지지 않게(RoomController.SetMirrorFloor).</summary>
        public float HealthFloor;

        public void TakeDamage(float amount)
        {
            var before = CurrentHealth;
            CurrentHealth = Mathf.Max(Mathf.Min(HealthFloor, before), CurrentHealth - amount);
            if (before > CurrentHealth)
                OnDamaged?.Invoke(before - CurrentHealth);
        }

        /// <summary>공격력 그대로 넘기지 않고 이걸 거치면 크리 확률을 굴려서 필요하면
        /// CriticalDamageMultiplier를 곱한 데미지를 돌려준다 - 몹은 CriticalChanceRate가 항상
        /// 0이라 자연히 크리가 안 뜬다(별도 분기 필요 없음).</summary>
        public float RollAttackDamage(out bool isCritical)
        {
            var chance = EffectiveCriticalChance;
            isCritical = chance > 0f && Rng.NextDouble() < chance;
            return isCritical ? AttackPower * CriticalDamageMultiplier : AttackPower;
        }

        /// <summary>적의 공격처럼 "받는 피해"는 이걸로 - 피해 감소를 적용한 실제 피해량을 돌려준다(팝업 표시용).</summary>
        /// <summary>플레이어가 받은 피해 누적(TakeIncomingDamage는 플레이어만 쓴다) - 봇의 방당 받은 피해 측정용.</summary>
        public static double IncomingDamageTotal;

        /// <summary>보호막 아이템 - 다음 피해 1회 무효.</summary>
        public bool BlockNextHit;

        // ---- 갑옷 고유 효과(플레이어만) - 보호막은 방마다(PlayerActor.OnRoomEntered), 불굴/응급 처치는 시도마다(OnAttemptStarted) 채운다 ----
        /// <summary>보호막 - 피해를 먼저 흡수하는 체력.</summary>
        public float Shield;
        /// <summary>불굴 - 이번 시도에서 아직 안 썼으면 true(죽을 피해를 체력 1로 버팀).</summary>
        public bool UndyingReady;
        /// <summary>응급 처치 - 이번 시도에서 아직 안 썼으면 true.</summary>
        public bool EmergencyHealReady;
        /// <summary>유물 "불사조 깃털" - 이번 시도에서 아직 안 썼으면 true(죽으면 체력 30%로 부활).</summary>
        public bool ReviveReady;
        /// <summary>무한 모드 유물 "두 번째 심장" - 층마다 1번(PlayerActor가 시도 시작에 채운다).</summary>
        public bool EndlessReviveReady;
        /// <summary>퍼즐·미니게임 방 안 - 체력이 0이 되면 죽는 대신 퍼즐 실패(체력 복구)라, 두 번째 숨·모래시계를 쓰지 않는다(RoomController.Puzzle이 켜고 끈다).</summary>
        public static bool RevivesSuspended;
        /// <summary>불굴/응급 처치가 발동했을 때 알림(메시지 표시용).</summary>
        public System.Action<string> OnArmorEffect;
        /// <summary>유물 "불사조 깃털"으로 되살아난 직후 - 플레이어를 안전한 칸으로 옮긴다(PlayerActor).</summary>
        public System.Action OnRevived;

        private static readonly System.Random ReadRng = new System.Random();

        /// <summary>봇 통계용 - 유물 "기사의 기억"으로 피한 횟수.</summary>
        public static int KnightMemoryReadCount;

        /// <summary>특성 "칼날 방패" - 플레이어가 이번 턴에 돌았으면 1보다 작다(PlayerActor.SpinActive).</summary>
        public float GuardDamageFactor = 1f;

        public float TakeIncomingDamage(float rawDamage)
        {
            if (BlockNextHit)
            {
                BlockNextHit = false;
                return 0f;
            }
            if (Relics.Has(RelicType.KnightMemory) && ReadRng.NextDouble() < Relics.KnightMemoryReadChance)
            {
                KnightMemoryReadCount++;
                Relics.Mark(RelicType.KnightMemory);
                OnArmorEffect?.Invoke(Loc.T("간파! 공격을 읽고 피했다"));
                return 0f; // 히든 유물 "기사의 기억"
            }
            var reduction = Mathf.Clamp(DamageReductionRate, -MaxDamageReduction, MaxDamageReduction);
            var damage = rawDamage * (1f - reduction);
            if (Relics.Has(RelicType.IronSkin)) // 유물 "철의 피부" - 카드 피해 감소(상한 30%)와 별도로 곱한다
            {
                Relics.Mark(RelicType.IronSkin);
                damage *= Relics.IronSkinDamageFactor;
            }
            damage *= Relics.RecurrenceMultiplier; // 유물 "윤회의 염주"
            damage *= Curses.DamageTakenMultiplier; // 저주 계약(분노·무모) - 플레이어만 이 함수로 맞는다
            damage *= RunBuffs.DamageTakenMultiplier; // 방 이벤트 "모루"
            damage *= GuardDamageFactor;
            damage *= EndlessBoons.DamageTakenMultiplier; // 무한 모드 유물(유리 대포·거북 등딱지) // 특성 "칼날 방패" - 이번 턴에 돌았으면(PlayerActor가 켜고 끈다)

            var absorbed = Mathf.Min(Shield, damage);
            Shield -= absorbed;
            var toHealth = damage - absorbed;
            if (TutorialStage.Active && toHealth >= CurrentHealth)
                toHealth = Mathf.Max(0f, CurrentHealth - 1f); // 튜토리얼 스테이지 - 죽지 않는다
            if (BossRush.TrailerInvincible && toHealth >= CurrentHealth - MaxHealth * 0.3f)
            {
                toHealth = 0f; // 트레일러 촬영 - 맞는 연출은 그대로, 체력이 30% 밑으로는 안 내려가게(죽지 않는다, 10층은 예외)
                CurrentHealth = MaxHealth;
            }

            if (UndyingReady && toHealth >= CurrentHealth)
            {
                UndyingReady = false;
                toHealth = Mathf.Max(0f, CurrentHealth - 1f);
                OnArmorEffect?.Invoke(Loc.T("불굴! 체력 1로 버텼다"));
            }
            TakeDamage(toHealth);
            if (Relics.Has(RelicType.IronSkin) && !IsDead && toHealth > 0f) // 유물 "철의 피부" - 받은 피해의 5% 회복
                Heal(toHealth * Relics.IronSkinHealRate);

            if (IsDead && ReviveReady && !RevivesSuspended)
            {
                ReviveReady = false;
                Relics.Mark(RelicType.SecondWind);
                CurrentHealth = MaxHealth * Relics.SecondWindHealRate;
                OnArmorEffect?.Invoke(Loc.T("불사조 깃털! 다시 일어섰다"));
                OnRevived?.Invoke();
            }
            if (IsDead && EndlessReviveReady && !RevivesSuspended) // 무한 모드 유물 "두 번째 심장"
            {
                EndlessReviveReady = false;
                Relics.Mark(RelicType.SecondHeart);
                CurrentHealth = MaxHealth * EndlessBoons.SecondHeartHealRate;
                OnArmorEffect?.Invoke(Loc.T("두 번째 심장! 다시 뛰기 시작했다"));
                OnRevived?.Invoke();
            }
            if (IsDead && !RevivesSuspended && RunBuffs.ConsumeRevive()) // 방 이벤트 "시간의 모래시계"
            {
                CurrentHealth = MaxHealth * RunBuffs.ReviveHealth;
                OnArmorEffect?.Invoke(Loc.F("시간의 모래시계가 깨졌다! 체력 {0:0}%로 되살아났다", RunBuffs.ReviveHealth * 100f));
                OnRevived?.Invoke();
            }

            if (EmergencyHealReady && !IsDead && CurrentHealth < MaxHealth * EquipmentEffects.EmergencyThreshold)
            {
                EmergencyHealReady = false;
                Heal(MaxHealth * EquipmentEffects.EmergencyHealRate);
                OnArmorEffect?.Invoke(Loc.T("응급 처치! 체력 회복"));
            }

            IncomingDamageTotal += damage;
            return damage;
        }

        public void Heal(float amount)
        {
            if (amount <= 0f || IsDead)
                return;
            CurrentHealth = Mathf.Min(MaxHealth, CurrentHealth + amount);
        }

        /// <summary>카드의 "최대체력 ±N%"용 - 성장 몫만 배율로 바꾸고(장비/영약 몫은 그대로) 현재 체력이 넘치면 잘라낸다.</summary>
        public void MultiplyMaxHealth(float factor)
        {
            BaseMaxHealth = Mathf.Max(1f, BaseMaxHealth * factor);
            CurrentHealth = Mathf.Min(CurrentHealth, MaxHealth);
        }

        /// <summary>"현재 체력 -N%" 카드 손해용 - 이걸로는 절대 죽지 않게 최소 1은 남긴다.</summary>
        public void LoseCurrentHealthPercent(float percent)
        {
            CurrentHealth = Mathf.Max(1f, CurrentHealth * (1f - percent));
        }

        /// <summary>피의 제단 - 체력을 깎되 이걸로는 죽지 않게 최소 1은 남긴다.</summary>
        public void LoseHealth(float amount)
        {
            CurrentHealth = Mathf.Max(1f, CurrentHealth - amount);
        }

        public void FullHeal()
        {
            CurrentHealth = MaxHealth;
        }

        /// <summary>레벨업 업그레이드 카드 전용 - 최대체력을 올리고, healToo면 그만큼 즉시 회복도 준다.</summary>
        public void IncreaseMaxHealth(float amount, bool healToo)
        {
            BaseMaxHealth += amount;
            if (healToo)
                CurrentHealth = Mathf.Min(MaxHealth, CurrentHealth + amount);
        }
    }
}
