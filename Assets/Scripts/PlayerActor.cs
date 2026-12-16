using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

namespace LoopRogue
{
    /// <summary>방향키 1회 입력 = 1턴. 빈 칸이면 이동, 적이 있는 칸이면 이동 대신 그 적을
    /// 공격(bump-to-attack) - 공격 자체를 직접 조작하지 않는다, 어디로 움직일지만 정하면 나머지는
    /// 자동이다. 플레이어 행동이 끝나면 곧바로 방의 몹 전체가 한 번씩 행동한다(RoomController.
    /// RunEnemyTurns) - 이 왕복 하나가 "턴 1회".</summary>
    public class PlayerActor : GridActor
    {
        private static readonly Color PlayerColor = new Color(0.25f, 0.55f, 1f);
        private const int ExpPerKill = 8;       // 스테이지 배율 곱하기 전 기본값
        private const int ExpPerBossKill = 80;  // 골드처럼 일반 몹의 10배

        // ---- 스킬(처음부터 보유, 턴 쿨타임) - Q 대시, E 회전 베기 ----
        public static int DashRange => Relics.Has(RelicType.ChargeHorn) ? Relics.ChargeHornDashRange : 3; // 유물 "돌진의 뿔"
        /// <summary>대시가 몹을 뚫고 지나가며 길 위의 몹을 모두 벤다 - 유물 "돌진의 뿔"(10-29 사용자, 예전엔 대시 피해 +50%. 이 효과는 원래 "그림자 걸음"이었다).</summary>
        public static bool DashPierces => Relics.Has(RelicType.ChargeHorn);
        public const int DashCooldownTurns = 5;
        public const int SpinCooldownTurns = 6;
        public static float SpinDamageRate => Relics.Has(RelicType.SpinningBlade) ? Relics.SpinningBladeDamageRate : 0.4f; // 유물 "회전 칼날"(11-02 사용자 너프 80 → 40%)

        private static readonly Vector2Int[] SpinOffsetsBase =
        {
            new Vector2Int(-1, -1), new Vector2Int(0, -1), new Vector2Int(1, -1),
            new Vector2Int(-1, 0), new Vector2Int(1, 0),
            new Vector2Int(-1, 1), new Vector2Int(0, 1), new Vector2Int(1, 1),
        };

        private static readonly Vector2Int[] SpinOffsetsCross =
        {
            new Vector2Int(-1, -1), new Vector2Int(0, -1), new Vector2Int(1, -1),
            new Vector2Int(-1, 0), new Vector2Int(1, 0),
            new Vector2Int(-1, 1), new Vector2Int(0, 1), new Vector2Int(1, 1),
            new Vector2Int(0, -2), new Vector2Int(0, 2), new Vector2Int(-2, 0), new Vector2Int(2, 0),
        };

        /// <summary>회전 베기 범위 - 유물 "십자 문장"이면 상하좌우 2칸까지.</summary>
        private static Vector2Int[] SpinOffsets => Relics.Has(RelicType.CrossCrest) ? SpinOffsetsCross : SpinOffsetsBase;

        private static readonly Vector2Int[] Around8 =
        {
            new Vector2Int(-1, -1), new Vector2Int(0, -1), new Vector2Int(1, -1),
            new Vector2Int(-1, 0), new Vector2Int(1, 0),
            new Vector2Int(-1, 1), new Vector2Int(0, 1), new Vector2Int(1, 1),
        };

        private static readonly Vector2Int[] Around4 = { Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right };

        /// <summary>남은 쿨타임(행동 횟수). 0이면 사용 가능. 스킬을 쓰면 N이 되고 이후 행동(이동/공격/대기/스킬) 1번마다 1씩 준다.</summary>
        public int DashCooldown { get; private set; }
        public int SpinCooldown { get; private set; }

        /// <summary>마지막으로 쓴 스킬(대시·회전 베기, 없으면 Other) - 기억하는 기사의 "기억 재현"이 따라 한다. 방에 들어갈 때 지운다.</summary>
        public AttackStyle LastSkill { get; private set; }
        /// <summary>Q를 눌러 대시 방향을 고르는 중(다음 방향키 = 대시, Q 다시 = 취소).</summary>
        public bool IsAimingDash { get; private set; }

        /// <summary>거미줄 속박 - 0보다 크면 이동·대시 불가(공격/회전 베기/대기는 가능). 행동 1번마다 1씩 준다.</summary>
        public int RootedTurns { get; private set; }

        /// <summary>방패병 정면을 때려서 피해가 줄어든 누적 횟수(봇 통계용).</summary>
        public static int ShieldBlockCount;

        /// <summary>플레이어가 몹을 잡은 순간(봇 통계용) - 직접 타격·폭탄·반사 등 ClaimKill 공통 경로에서 부른다.</summary>
        public static event Action<EnemyActor> EnemyKilled;

        /// <summary>거미줄에 맞았을 때(EnemyActor 거미가 부른다). 정화제 효과 중엔 무시.</summary>
        public void ApplyRoot(int turns)
        {
            if (WebImmuneTurns > 0)
                return;
            RootedTurns = Mathf.Max(RootedTurns, turns);
            IsAimingDash = false;
            AimingItem = null;
        }

        // ---- 아이템 ----
        /// <summary>방향을 고르는 중인 아이템(퀵슬롯/인벤토리에서 고른 횃불·폭탄·미끼·덫). 다음 방향키 = 사용, 같은 키 = 취소.</summary>
        public ItemType? AimingItem { get; private set; }
        /// <summary>정화제 - 남은 턴 동안 거미줄 무시.</summary>
        public int WebImmuneTurns { get; private set; }
        /// <summary>반사 부적 - 남은 턴 안에 맞는 보스 예고 공격 1회를 되돌린다.</summary>
        public int ReflectTurns { get; private set; }
        /// <summary>연막 - 쓴 순간 주변 몹이 "연막 속"이 되고, 플레이어가 공격하기 전까지(또는 다음 방까지) 유지된다(사용자 결정:
        /// 사람은 봇처럼 늘 최선수를 두지 않으니 괜찮다). 그동안 캐릭터는 반투명.</summary>
        public bool InSmoke { get; private set; }
        private const float SmokeAlpha = 0.35f;
        private readonly List<EnemyActor> _smokedEnemies = new List<EnemyActor>();

        /// <summary>공격하는 순간(몹을 때림 / 폭탄 던짐) 연막이 걷힌다 - 걸려 있던 몹이 다시 움직인다.</summary>
        private void BreakSmoke()
        {
            if (!InSmoke)
                return;
            InSmoke = false;
            foreach (var e in _smokedEnemies)
                if (e != null)
                    e.SetInSmoke(false);
            _smokedEnemies.Clear();
            if (HitFeedback.Enabled)
                DeathBurst.Spawn(transform.position, new Color(0.62f, 0.64f, 0.7f), count: 12, speed: 3f, size: 0.25f);
        }

        private static readonly System.Random ItemRng = new System.Random();

        /// <summary>보스 예고 공격에 맞는 순간 BossBrain이 부른다 - 반사 부적이 켜져 있으면 써버리고 true.</summary>
        /// <summary>반사 부적(10-16 사용자) - 켜져 있으면 이번 보스 공격(예고 공격·평타·4층 포탑 파동)을 막고, 내 평타 한 대만큼(치명타는 따로 굴림)
        /// target에게 되돌린다. 무적이면 0(받는 피해 배율). 한 번 막으면 꺼진다(5턴이 지나도 꺼짐). 막았으면 true - 호출부는 피해를 주지 않는다.</summary>
        public bool ReflectInto(EnemyActor target, RoomController room)
        {
            if (!TryConsumeReflect())
                return false;
            if (target == null || target.Stats.IsDead)
                return true;
            var damage = Stats.RollAttackDamage(out var isCritical) * target.DamageTakenMultiplier;
            target.Stats.TakeDamage(damage);
            DamagePopup.Spawn(target.transform.position, damage, new Color(0.6f, 0.9f, 1f), isCritical);
            if (HitFeedback.Enabled)
            {
                Fx.Play("hit_spark", target.transform.position, 1.5f, tint: new Color(0.6f, 0.9f, 1f));
                ActorJuice.Get(target).Flash(new Color(0.6f, 0.9f, 1f));
            }
            room?.ShowMessage(isCritical ? Loc.T("반사 부적! 보스의 공격을 치명타로 되돌렸다") : Loc.T("반사 부적! 보스의 공격을 되돌렸다"));
            room?.HandleBossDamagedByItem(target); // 그걸로 죽었으면 처치 처리
            return true;
        }

        /// <summary>5층 환각(감염 1부터, 예고가 거꾸로 보임) / 혼란(감염 2부터, 방향키 반대) - HUD 표시용.</summary>
        public int Infection => _room != null ? _room.PlayerInfection : 0;
        public bool IsHallucinating => _room != null && _room.PlayerHallucinating;
        public bool IsConfused => _room != null && _room.PlayerConfused;

        public bool TryConsumeReflect()
        {
            if (ReflectTurns <= 0)
                return false;
            ReflectTurns = 0;
            return true;
        }

        /// <summary>아이템 쓰기 - 방향이 필요한 아이템은 dir가 있어야 한다. 쓸 수 없으면 false(턴 소모 없음, 아이템 그대로).</summary>
        public bool TryUseItem(ItemType type, Vector2Int? dir)
        {
            if (!Inventory.Has(type) || !Inventory.IsInQuickSlot(type))
                return false; // 퀵슬롯에 등록된 것만 쓸 수 있다
            if (ItemInfo.NeedsDirection(type) && !dir.HasValue)
                return false;

            Vector2Int target = default;
            if (type == ItemType.Bomb)
            {
                if (!PreviewBomb(dir.Value, out target))
                    return false;
            }
            else if (ItemInfo.NeedsDirection(type))
            {
                target = GridPos + dir.Value;
                if (type == ItemType.Torch && _room.IsAltar(target))
                {
                    // 불 꺼진 제단 쪽으로 횃불 - 벽화의 방으로(10-19). 몹이 남아 있으면 안 쓰고 안내만.
                    if (!_room.AltarReady(out var why))
                    {
                        _room.ShowMessage(why);
                        return false;
                    }
                }
                else if (!_room.CanPlaceAt(target))
                    return false;
            }
            else if (type == ItemType.Cleanse && RootedTurns <= 0 && WebImmuneTurns > 0 && _room.CleanseGimmick(GridPos, dryRun: true).Count == 0)
            {
                return false;
            }

            // 아이템은 턴을 쓰지 않는다(10-14 사용자) - 써도 몹이 행동하지 않고 쿨타임·거미줄·반사 남은 턴도 그대로. 같은 턴에 이어서 움직이거나 때릴 수 있다.
            if (EquipmentEffects.Has(ItemSlot.Accessory, 2) && ItemRng.NextDouble() < EquipmentEffects.ItemSaveChance)
            {
                _room.ShowMessage(Loc.F("절약! {0}이(가) 남았다", ItemInfo.Name(type))); // 반지 "절약"
                PlayLog.ItemUsed(type, saved: true);
            }
            else
            {
                Inventory.Consume(type);
                PlayLog.ItemUsed(type, saved: false);
            }
            ApplyItem(type, target);
            HitFeedback.OnItemUsed(this, type, target);
            TutorialStage.NotifyItemUsed(type, _room); // 튜토리얼 아이템 방 - 써 본 아이템 체크
            return true;
        }

        private void ApplyItem(ItemType type, Vector2Int target)
        {
            switch (type)
            {
                case ItemType.Torch:
                    if (_room.IsAltar(target))
                    {
                        _room.LightAltar();
                        break;
                    }
                    _room.PlaceTorch(target);
                    _room.ShowMessage(Loc.T("횃불을 놓았다"));
                    break;
                case ItemType.Bomb:
                    BreakSmoke(); // 폭탄도 공격
                    _room.ThrowBomb(target);
                    _room.ShowMessage(Loc.T("폭탄을 던졌다! 다음 턴에 터진다"));
                    break;
                case ItemType.Decoy:
                    _room.PlaceDecoy(target);
                    _room.ShowMessage(Loc.F("미끼! {0}턴 동안 몹들이 허수아비를 노린다", ItemInfo.DecoyTurns));
                    break;
                case ItemType.Trap:
                    _room.PlaceTrap(target, target - GridPos); // 덫은 늘 옆 칸 - 그 방향으로 2x2
                    _room.ShowMessage(Loc.T("덫을 놓았다"));
                    break;
                case ItemType.Smoke:
                    // 방 안 몹 전부(보스 포함, 10-19 사용자 - 멀리 있던 몹이 계속 때리는 게 이상했다). 나중에 나온 몹은 EnemyActor.TakeTurn이 막는다.
                    // 연막 속에서도 턴은 그대로 흐른다(기믹 제한 턴·남은 턴은 몹 턴 끝 RoomController가 센다).
                    foreach (var e in _room.Enemies)
                    {
                        if (e == null || e.Stats.IsDead)
                            continue;
                        e.SetInSmoke(true);
                        if (!_smokedEnemies.Contains(e))
                            _smokedEnemies.Add(e);
                    }
                    InSmoke = true;
                    if (HitFeedback.Enabled)
                        DeathBurst.Spawn(transform.position, new Color(0.62f, 0.64f, 0.7f), count: 30, speed: 4f, size: 0.4f);
                    _room.ShowMessage(Loc.T("연막! 공격하기 전까지 몹들이 플레이어를 못 찾는다"));
                    break;
                case ItemType.Cleanse:
                {
                    RootedTurns = 0;
                    WebImmuneTurns = ItemInfo.CleanseImmuneTurns;
                    var cleansed = _room.CleanseGimmick(GridPos); // 4층 점액 씻기·5층 감염 -1
                    _room.ShowMessage(cleansed.Count > 0 ? Loc.F("정화제! {0}", string.Join(", ", cleansed)) : Loc.T("정화제! 거미줄이 풀렸다"));
                    if (HitFeedback.Enabled)
                    {
                        // 초록 기운이 몸을 감쌌다가 퍼지며 풀려나간다
                        var cleanse = new Color(0.45f, 1f, 0.55f);
                        ActorJuice.Get(this).Flash(cleanse);
                        AuraEffect.Spawn(transform, new Color(0.45f, 1f, 0.55f, 0.9f));
                        DeathBurst.Spawn(transform.position, new Color(0.55f, 1f, 0.6f), count: 16, speed: 5f, size: 0.14f);
                    }
                    break;
                }
                case ItemType.Flash:
                {
                    var mirrorKept = false;
                    foreach (var e in _room.Enemies.Where(b => b != null && b.IsBoss && !b.Stats.IsDead))
                    {
                        // 10층 거울 파편(4연격)은 섬광탄으로 못 막는다 - 기절은 걸리지만 깔린 파편은 그대로 터진다.
                        if (e.MirrorShardsActive)
                            mirrorKept = true;
                        else
                            e.CancelBossPattern(_room);
                        e.Stun(ItemInfo.FlashBossStunTurns);
                    }
                    foreach (var e in _room.EnemiesWithin(GridPos, ItemInfo.FlashRadius).Where(m => !m.IsBoss))
                        e.Stun(ItemInfo.FlashEnemyStunTurns);
                    _room.ShowMessage(mirrorKept ? Loc.T("섬광탄! 보스는 비틀거리지만 거울 파편은 멈추지 않는다") : Loc.T("섬광탄! 보스의 공격이 취소됐다"));
                    break;
                }
                case ItemType.Reflect:
                    ReflectTurns = ItemInfo.ReflectTurns;
                    _room.ShowMessage(Loc.F("반사 부적! {0}턴 안에 맞는 보스 공격 한 번을 막고 되돌린다", ItemInfo.ReflectTurns));
                    break;
                case ItemType.Weakness:
                    foreach (var e in _room.EnemiesWithin(GridPos, ItemInfo.WeaknessRadius))
                        e.MarkVulnerable();
                    foreach (var e in _room.Enemies.Where(b => b != null && b.IsBoss && !b.Stats.IsDead))
                        e.MarkVulnerable();
                    _room.ShowMessage(Loc.T("약점 표식! 받는 피해가 늘어난다"));
                    break;
                case ItemType.Barrier:
                    Stats.BlockNextHit = true;
                    _room.ShowMessage(Loc.T("보호막! 다음 피해 1회 무효"));
                    break;
            }
        }

        /// <summary>폭탄이 떨어질 칸 - 최대 BombRange칸 앞, 벽/몹 앞에서 멈춘다(몹 바로 앞에 떨어짐). 한 칸도 못 가면 막힌 옆 칸
        /// 자체에 터뜨린다(벽 부수기용). 방 밖이면 false. 봇도 같은 계산을 쓴다.</summary>
        public bool PreviewBomb(Vector2Int dir, out Vector2Int target)
        {
            target = GridPos;
            for (var i = 0; i < ItemInfo.BombRange; i++)
            {
                var next = target + dir;
                if (!Map.IsInBounds(next) || Map.IsWall(next) || Map.GetActorAt(next) != null)
                {
                    if (target == GridPos && Map.IsInBounds(next))
                        target = next;
                    break;
                }
                target = next;
            }
            return target != GridPos;
        }

        /// <summary>퀵슬롯/인벤토리에서 아이템을 골랐을 때 - 방향이 필요하면 고르기 모드, 아니면 바로 쓴다.</summary>
        public void SelectItem(ItemType type)
        {
            if (!CanAct || !Inventory.Has(type))
                return;
            if (_room.Puzzle != null && !_room.Puzzle.AllowsTools)
            {
                _room.ShowMessage(Loc.T("여기선 스킬·아이템을 쓸 수 없다")); // 인벤토리 창에서 고른 경우
                return;
            }
            if (TutorialStage.Blocks(Tutorial.Act.Item, _room, type))
            {
                AimingItem = null;
                return; // 튜토리얼 - 이 방 안내에 없는 아이템
            }
            IsAimingDash = false;
            if (ItemInfo.NeedsDirection(type))
            {
                AimingItem = AimingItem == type ? (ItemType?)null : type;
                return;
            }
            AimingItem = null;
            if (!TryUseItem(type, null))
                _room.ShowMessage(Loc.T("지금은 쓸 수 없다"));
        }

        /// <summary>자동 플레이 봇용.</summary>
        public bool BotUseItem(ItemType type, Vector2Int? dir = null) => CanAct && TryUseItem(type, dir);

        public LevelSystem Levels { get; private set; }

        /// <summary>적을 때릴 때마다(데미지 적용 직후) 그 적을 알린다 - GameHUD가 상단 타겟 체력바에 쓴다.</summary>
        public event Action<EnemyActor> OnAttackedEnemy;

        private RoomController _room;
        private SpriteRenderer _renderer;
        private SpriteAnimator _anim; // 전용 도트 그림(Resources/Sprites/Player)이 있으면 4방향 대기·걷기·공격

        private const string PlayerSpriteSet = "Player";
        internal const float PlayerSpriteScale = 1.25f; // 64x64 캔버스에 몸이 40px 남짓 - 예전 그림(48px, 0.9칸)과 비슷한 키

        public void Initialize(RoomController room)
        {
            _room = room;
            Stats = CreateStartStats(out var levels);
            Levels = levels;
            Levels.OnLevelUp += _ => HitFeedback.OnLevelUp(this); // 금빛 기둥

            // 전용 도트 그림(노란 머리 대검 용사, 4방향 대기·걷기·공격 - Resources/Sprites/Player). 없으면 파란 사각형.
            // (예전에 빌려 쓰던 StoryRPG 어쌔신 그림은 출처가 불확실해서 스팀 출시 전에 지웠다.)
            // 11-03: 장비 등급별 용사(HeroLook - 몸 겹 = 방어구 등급, 무기 겹 = 무기 등급). 등급 그림이 없으면 예전 세트(PlayerSpriteSet).
            var playerSprite = HeroLook.FirstFrame() ?? SpriteAnimator.FirstFrame(PlayerSpriteSet);
            if (playerSprite != null)
            {
                _renderer = VisualUtil.CreateSpriteVisual(gameObject, playerSprite, GridConstants.CellSize * PlayerSpriteScale, sortingOrder: 2); // 무기 겹이 앞(3)·뒤(1)
                _anim = gameObject.AddComponent<SpriteAnimator>();
                HeroLook.Attach(gameObject, _anim, _renderer);
            }
            else
                _renderer = VisualUtil.CreateSquareVisual(gameObject, PlayerColor, GridConstants.CellSize * 0.65f, sortingOrder: 1);
            StatusIcons.AttachToPlayer(this); // 보호막·반사 부적·거미줄 면역 표시

            Stats.OnArmorEffect = message => _room.ShowMessage(message);
            Stats.OnRevived = MoveToSafeTile;
        }

        /// <summary>던전에 들어갈 때의 스탯·레벨 - 로비에 들렀다 온 판이면 저장 복원, 아니면 새 판.
        /// 로비 Tab 능력치 창(LobbyStatPanel)도 이걸로 "지금 들어가면 시작할 스탯"을 보여 준다.</summary>
        public static CharacterStats CreateStartStats(out LevelSystem levels)
        {
            RunProgress.EnsureLoaded();
            CharacterStats stats;
            if (RunProgress.HasSavedRun)
            {
                // 로비를 들렀다가 돌아온 경우 - 씬이 새로 뜨면서 이 오브젝트 자체가 완전히 새로
                // 만들어졌으니(코드로 씬을 구성하는 이 프로젝트 특성상), 넘어가기 직전에 저장해둔
                // 레벨/경험치/스탯을 그대로 복원한다. 스냅샷은 "장비/영약 포함 합계"라 저장 시점의 장비/영약 몫을 빼서
                // 성장 몫을 되살리고, 고정 몫은 지금 장비/영약으로 새로 채운다(그 사이 로비에서 산 것도 자연히 포함).
                var addedHealth = RunProgress.CurrentPermanentHealth() - RunProgress.PermanentHealthAtSave;
                var addedCritical = RunProgress.CurrentPermanentCritical() - RunProgress.PermanentCriticalAtSave;
                stats = new CharacterStats(
                    Mathf.Max(1f, RunProgress.MaxHealth - RunProgress.PermanentHealthAtSave),
                    Mathf.Max(1f, RunProgress.AttackPower - RunProgress.PermanentAttackAtSave))
                {
                    FixedMaxHealth = RunProgress.CurrentPermanentHealth(),
                    FixedAttack = RunProgress.CurrentPermanentAttack(),
                    CurrentHealth = RunProgress.CurrentHealth + addedHealth,
                    CriticalChanceRate = RunProgress.CriticalChanceRate + addedCritical,
                    DamageReductionRate = RunProgress.DamageReductionRate,
                    LifeStealRate = RunProgress.LifeStealRate,
                    RoomShieldCardRate = RunProgress.RoomShieldCardRate,
                    KillHealRate = RunProgress.KillHealRate,
                    ExpBonusRate = RunProgress.ExpBonusRate,
                    GoldBonusRate = RunProgress.GoldBonusRate,
                };
                levels = new LevelSystem(stats);
                levels.RestoreProgress(RunProgress.Level, RunProgress.Exp, RunProgress.ExpToNext);
            }
            else
            {
                // 첫 시작(또는 로비를 거치지 않은 평범한 루프 리셋) - 기본 스탯(성장 몫) + 장비/영약(고정 몫).
                // 장비/영약은 GoldWallet처럼 영구 저장이라 매 런 시작마다 다시 채운다.
                stats = new CharacterStats(maxHealth: 30f, attackPower: 6f)
                {
                    FixedMaxHealth = RunProgress.CurrentPermanentHealth(),
                    FixedAttack = RunProgress.CurrentPermanentAttack(),
                    CriticalChanceRate = RunProgress.CurrentPermanentCritical(), // 영약 + 칭호
                };
                // 12-16 피의 계약서를 이미 갖고 새 판(엔딩에서 다음 회차로 가져감, 로비를 안 거치고 껐다 켬)이면 얻을 때(Relics.Acquire) 깎던
                // 최대 체력 -20%가 빠져서 흡혈 상한 70%만 남았다 - 새 판 성장 몫에도 깎는다(저장 복원 쪽은 스냅샷에 이미 들어 있다).
                if (Relics.Has(RelicType.BloodPact))
                    stats.MultiplyMaxHealth(Relics.BloodPactHealthFactor);
                stats.FullHeal();
                levels = new LevelSystem(stats);
            }
            return stats;
        }

        /// <summary>에디터 보스 러시 - 저장(RunProgress)을 바꿔 끼운 뒤 지금 플레이어의 스탯·레벨을 그 값으로 다시 맞추고 체력을 채운다.
        /// Stats/Levels 객체는 HUD가 붙들고 있어서 새로 만들지 않고 값만 덮어쓴다(Initialize의 저장 복원과 같은 계산).</summary>
        public void ReloadStatsFromSave()
        {
            RunProgress.EnsureLoaded();
            if (!RunProgress.HasSavedRun)
                return;
            Stats.BaseMaxHealth = Mathf.Max(1f, RunProgress.MaxHealth - RunProgress.PermanentHealthAtSave);
            Stats.BaseAttack = Mathf.Max(1f, RunProgress.AttackPower - RunProgress.PermanentAttackAtSave);
            Stats.FixedMaxHealth = RunProgress.CurrentPermanentHealth();
            Stats.FixedAttack = RunProgress.CurrentPermanentAttack();
            Stats.CriticalChanceRate = RunProgress.CriticalChanceRate + (RunProgress.CurrentPermanentCritical() - RunProgress.PermanentCriticalAtSave);
            Stats.DamageReductionRate = RunProgress.DamageReductionRate;
            Stats.LifeStealRate = RunProgress.LifeStealRate;
            Stats.RoomShieldCardRate = RunProgress.RoomShieldCardRate;
            Stats.KillHealRate = RunProgress.KillHealRate;
            Stats.ExpBonusRate = RunProgress.ExpBonusRate;
            Stats.GoldBonusRate = RunProgress.GoldBonusRate;
            Stats.FullHeal();
            Levels.RestoreProgress(RunProgress.Level, RunProgress.Exp, RunProgress.ExpToNext);
        }

        /// <summary>두 번째 숨으로 부활하면 몹에게서 먼 안전한 칸으로 옮긴다 - 제자리면 같은 몹 턴에 남은 몹들이
        /// 계속 때려서 부활하자마자 다시 죽었다(사용자 결정: 안전지역으로 이동).</summary>
        private void MoveToSafeTile()
        {
            if (_room == null)
                return;
            var safe = _room.FindSafeTile(GridPos);
            if (safe == GridPos)
                return;
            var from = transform.position;
            Map.MoveActor(this, safe);
            HitFeedback.OnDash(this, from);
        }

        /// <summary>방을 깔 때마다(RoomController.LoadRoom) - 갑옷 "보호막"을 다시 채운다.</summary>
        public void OnRoomEntered()
        {
            // 연막은 그 방에서만 - 새 방에 들어가면 걷힌다(몹 목록은 이미 새 방 것)
            InSmoke = false;
            _smokedEnemies.Clear();
            LastSkill = AttackStyle.Other;
            _spinHoldTurns = 0; // 회전 유지는 그 방에서만
            _spinJustUsed = false;
            foreach (var marked in _dashMarks.Keys)
                if (marked != null)
                    marked.DashMarks = 0;
            _dashMarks.Clear();
            ClearShadowEchoes();
            if (_dashChaining) // 연속 대시 중 방이 넘어갔으면 끊는다(새 방에서 조준이 켜진 채로 시작하지 않게)
            {
                _dashChaining = false;
                IsAimingDash = false;
                DashCooldown = DashCooldownMax;
            }
            _spinCount = 0;
            SpinActive = false;

            var shieldRate = (EquipmentEffects.Has(ItemSlot.Armor, 1) ? EquipmentEffects.RoomShieldRate : 0f) + Stats.RoomShieldCardRate; // 갑옷 효과 + 수호막 카드
            Stats.Shield = Stats.MaxHealth * shieldRate;
            _firstStrikeReady = Relics.Has(RelicType.FirstStrike); // 유물 "기습 단검"
            EndlessBoons.OnRoomEntered(this); // 무한 모드 - 보호막(거북 등딱지·수호막), 전투의 열기 초기화
            if (EquipmentEffects.HasMemorySet)
                Stats.BlockNextHit = true; // Unknown 세트 "기억의 벼림" - 방마다 처음 받는 피해 1번 무효

            _bannerReady = Relics.Has(RelicType.PhantomBanner); // 유물 "미끼 허수아비" - 방마다 1번(TryPhantomBanner)
        }

        private bool _bannerReady;

        /// <summary>유물 "미끼 허수아비" - 몹 턴이 끝났을 때(RoomController.EndOfEnemyTurns) 체력이 30% 아래면 방마다 1번,
        /// 내 둘레 8칸 중 몹에 가장 가까운 빈칸에 허수아비(7턴). 예전엔 방에 들어갈 때마다 옆에 생겨 길만 막았다(10-27 테스터 "선택할 이유가 없다").</summary>
        public void TryPhantomBanner()
        {
            if (!_bannerReady || Stats.IsDead || Stats.CurrentHealth > Stats.MaxHealth * Relics.PhantomBannerHealthRatio
                || _room.ActiveDecoy != null)
                return;
            var enemies = _room.Enemies.Where(e => e != null && !e.Stats.IsDead).ToList();
            if (enemies.Count == 0)
                return;
            var best = (Vector2Int?)null;
            var bestDist = int.MaxValue;
            foreach (var d in Around8)
            {
                var p = GridPos + d;
                if (!_room.CanPlaceAt(p))
                    continue;
                var dist = enemies.Min(e => GridMap.FootprintDistance(e, p));
                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = p;
                }
            }
            if (!best.HasValue)
                return;
            _bannerReady = false;
            Relics.Mark(RelicType.PhantomBanner);
            _room.PlaceDecoy(best.Value, Relics.PhantomBannerTurns);
            _room.ShowMessage(Loc.F("미끼 허수아비! {0}턴 동안 몹들의 공격을 받아 낸다", Relics.PhantomBannerTurns));
        }

        private bool _firstStrikeReady;

        /// <summary>유물 발동 표시 - && 사슬 안에서 쓰려고 늘 true.</summary>
        private static bool Mark(RelicType type)
        {
            Relics.Mark(type);
            return true;
        }
        private int _echoCount; // 유물 "메아리 방울" - 일반 공격 횟수
        private bool _echoReady; // 3번째 공격으로 대상이 죽어 아직 못 쓴 추가타 - 다음 일반 공격에

        /// <summary>새 시도(스테이지 입장, 사망 후 계속하기)마다 - 갑옷 "불굴"/"응급 처치"를 한 번씩 다시 채운다. 처음엔 방마다였는데
        /// 봇 측정에서 보스전 사망이 목표의 10~25%로 떨어져서 시도마다로 줄였다(사용자 결정 C안).</summary>
        public void OnAttemptStarted()
        {
            // 죽거나 로비를 다녀와 새 시도 - 지난 시도에 걸어둔 보호막·반사 부적·거미줄·면역·쿨타임·조준이 넘어오지 않게.
            Stats.BlockNextHit = false;
            ReflectTurns = 0;
            RootedTurns = 0;
            WebImmuneTurns = 0;
            DashCooldown = 0;
            SpinCooldown = 0;
            _dashReturnTurns = 0;
            _spinHoldTurns = 0;
            _spinJustUsed = false;
            _spinCount = 0;
            SpinActive = false;
            _dashChaining = false;
            ClearShadowEchoes();
            IsAimingDash = false;
            AimingItem = null;
            _comboCount = 0;
            Stats.UndyingReady = EquipmentEffects.Has(ItemSlot.Armor, 3);
            Stats.EmergencyHealReady = EquipmentEffects.Has(ItemSlot.Armor, 4);
            Stats.ReviveReady = Relics.Has(RelicType.SecondWind); // 유물 "불사조 깃털"
            Stats.EndlessReviveReady = EndlessBoons.SecondHeartReady; // 무한 모드 유물 "두 번째 심장"(층마다)
            EndlessSkills.ResetCooldowns();
        }

        // 검 "연격" - 일반 공격(방향키로 때리기) 횟수. 스킬은 안 센다.
        private int _comboCount;

        /// <summary>검 고유 효과로 붙는 피해 배율(1 + 보너스 합). countCombo면 이번 타격을 연격 횟수에 센다.</summary>
        private float WeaponEffectMultiplier(EnemyActor enemy, bool countCombo)
        {
            var tier = EquipmentEffects.Tier(ItemSlot.Weapon);
            if (tier == 0)
                return 1f;

            var bonus = 0f;
            if (countCombo)
            {
                _comboCount++;
                var every = tier >= 5 ? EquipmentEffects.ComboEveryUpgraded : EquipmentEffects.ComboEvery;
                if (_comboCount % every == 0)
                    bonus += tier >= 5 ? EquipmentEffects.ComboBonusUpgraded : EquipmentEffects.ComboBonus;
            }
            var hpRate = enemy.Stats.CurrentHealth / Mathf.Max(1f, enemy.Stats.MaxHealth);
            if (tier >= 2 && hpRate <= EquipmentEffects.ExecuteThreshold)
                bonus += EquipmentEffects.ExecuteBonus;
            if (tier >= 3 && enemy.IsBoss)
                bonus += EquipmentEffects.BossHunterBonus;
            if (tier >= 4 && enemy.Stats.CurrentHealth >= enemy.Stats.MaxHealth)
                bonus += EquipmentEffects.FirstStrikeBonus;
            return 1f + bonus;
        }

        /// <summary>지금 이동/공격 입력을 받을 수 있는 상태인지(키 입력과 자동 플레이 봇이 같은 조건을 쓴다).</summary>
        public bool CanAct => CanActBase && !IsSpinLocked; // 회전 유지 중엔 Update가 저절로 턴을 넘긴다(봇도 기다린다)

        private bool CanActBase => _room != null && !_room.IsInputLocked && !Levels.IsChoosingUpgrade && !Stats.IsDead && !PauseMenu.BlocksInput && !InventoryUI.IsOpen
                              && !NpcDialogUI.BlocksInput // 대화창을 닫은 키(Space/숫자)가 대기/퀵슬롯으로 또 읽히지 않게 닫힌 프레임까지
                              && !GachaReveal.BlocksInput; // Unknown 벼리기 연출(대장장이)

        /// <summary>자동 플레이 봇용 - 방향키 한 번 누른 것과 똑같이 한 턴 행동한다.</summary>
        public void BotAct(Vector2Int direction)
        {
            if (CanAct)
                TryAct(direction);
        }

        // 5층 감염 - 몸이 보랏빛으로 물들어 천천히 숨쉬듯(1단계 옅게, 2단계 짙게). 맞아서 번쩍이는 중(다른 색)이면 건드리지 않는다.
        private static readonly Color InfectTint1 = new Color(0.86f, 0.66f, 1f);
        private static readonly Color InfectTint2 = new Color(0.74f, 0.52f, 1f);

        /// <summary>연막 중이면 반투명 - 맞아서 번쩍이는 색(ActorJuice)이 덮어써도 투명도만은 매 프레임 다시 맞춘다.</summary>
        private void LateUpdate()
        {
            if (_renderer == null)
                return;
            var color = _renderer.color;
            if (!ActorJuice.IsFlashingNow(this))
            {
                var infection = Infection;
                var tint = infection <= 0 ? Color.white
                    : Color.Lerp(Color.white, infection == 1 ? InfectTint1 : InfectTint2, 0.8f + 0.2f * Mathf.Sin(Time.time * 3f));
                if (color.r != tint.r || color.g != tint.g || color.b != tint.b)
                {
                    color = new Color(tint.r, tint.g, tint.b, color.a);
                    _renderer.color = color;
                }
            }
            var alpha = InSmoke ? SmokeAlpha : 1f;
            if (!Mathf.Approximately(color.a, alpha))
            {
                color.a = alpha;
                _renderer.color = color;
            }
        }

        // ---- 10층 발악(RoomController.MirrorLastStand) - 사람은 누르는 즉시 움직이고(10-23 사용자 - 예전엔 0.6초 박자까지 모아 두었다가
        // 실행해 최대 LastStandTurnSeconds초 늦게 움직였다), LastStandTurnSeconds 동안 아무것도 안 하면 시간이 대기 턴을 넘긴다. 행동할 때마다 시계는 처음부터.
        // 봇은 원래대로 턴마다 바로 움직인다.
        private float _realtimeClock;

        private bool HandleRealtimeTurn(Vector2Int? direction)
        {
            if (_room == null || !_room.MirrorLastStand || GameHUD.AutoPlayActive)
            {
                _realtimeClock = 0f;
                return false;
            }
            if (_room.TickLastStandClock(Time.deltaTime))
            {
                _realtimeClock = 0f;
                Wait(); // 발악 시간이 다 됐다 - 한 턴 넘겨 기사가 바로 쓰러지게
                return true;
            }
            if (GameInput.Down(Key.R) && !IsAimingDash && CanDashReturn)
            {
                if (TryDashReturn())
                {
                    _realtimeClock = 0f;
                    return true;
                }
            }
            if (GameInput.Down(Key.Q))
            {
                if (RootedTurns > 0)
                    _room.ShowMessage(Loc.T("거미줄에 묶여 대시할 수 없다!"));
                else if (DashCooldown > 0)
                    _room.ShowMessage(Loc.F("대시는 {0}턴 뒤에 쓸 수 있다", DashCooldown));
                else
                    IsAimingDash = !IsAimingDash;
            }
            if (direction.HasValue)
            {
                var dash = IsAimingDash;
                IsAimingDash = false;
                if (dash && TryDash(direction.Value))
                {
                    _realtimeClock = 0f;
                    return true;
                }
                if (RootedTurns > 0) // 묶였으면 TryAct가 턴을 안 써서 시간이 멈춘다 → 제자리 대기로 한 턴
                {
                    _realtimeClock = 0f;
                    Wait();
                    return true;
                }
                if (Map.IsWalkable(GridPos + direction.Value))
                {
                    _realtimeClock = 0f;
                    TryAct(direction.Value);
                    return true;
                }
                // 벽·기사 쪽은 무시(턴을 안 쓴다) - 칼은 통하지 않고, 잘못 누른 키로 한 턴을 날리지 않게
            }
            else if (GameInput.Down(Key.Space))
            {
                _realtimeClock = 0f;
                Wait();
                return true;
            }

            _realtimeClock += Time.deltaTime;
            if (_realtimeClock < RoomController.LastStandTurnSeconds)
                return true;
            _realtimeClock = 0f;
            Wait(); // 아무것도 안 했으면 제자리 - 시간은 기다려 주지 않는다
            return true;
        }

        private void Update()
        {
            if (!CanActBase)
                return;
            if (IsSpinLocked)
            {
                _spinHoldClock += Time.deltaTime;
                if (_spinHoldClock < SpinHoldTickSeconds)
                    return;
                _spinHoldClock = 0f;
                BeginAction();
                PlayLog.Act("회전 유지");
                EndTurn(); // 여기서 한 바퀴(SpinHoldTick)
                return;
            }
            _spinHoldClock = 0f;


            Vector2Int? direction = null;
            if (GameInput.Down(Key.W) || GameInput.Down(Key.UpArrow))
                direction = Vector2Int.up;
            else if (GameInput.Down(Key.S) || GameInput.Down(Key.DownArrow))
                direction = Vector2Int.down;
            else if (GameInput.Down(Key.A) || GameInput.Down(Key.LeftArrow))
                direction = Vector2Int.left;
            else if (GameInput.Down(Key.D) || GameInput.Down(Key.RightArrow))
                direction = Vector2Int.right;
            if (direction.HasValue && GlitchRoom.Active == GlitchRoom.Rule.ReverseControls)
                direction = -direction.Value; // 오류방 - 방향이 뒤집혔다
            if (direction.HasValue && IsConfused)
                direction = -direction.Value; // 5층 혼란 - 감염 2부터 방향키가 뒤집힌다(10-16 사용자)

            if (InventoryUI.LastCloseFrame == Time.frameCount || RoomMapView.LastConfirmFrame == Time.frameCount)
                return; // 인벤토리를 닫은 키·시작 방을 확정한 스페이스가 이동/대기로 또 읽히지 않게

            if (HandleRealtimeTurn(direction))
                return; // 10층 발악 - 이동·대시·대기만, 시간이 턴을 넘긴다

            // 퍼즐·미니게임 방 - G로 포기, 몹과 싸우는 퍼즐이 아니면 스킬·아이템 금지
            var puzzle = _room.Puzzle;
            if (puzzle != null)
            {
                if (GameInput.Down(Key.G))
                {
                    puzzle.GiveUp();
                    return;
                }
                if (GameInput.Down(Key.H))
                {
                    puzzle.ShowRulesAgain(); // 설명 창 다시 보기
                    return;
                }
                if (puzzle.HandleKeys())
                    return; // 상자 밀기 [Z] 되돌리기 등
                if (!puzzle.AllowsTools && (GameInput.Down(Key.Q) || GameInput.Down(Key.E) || GameInput.Down(Key.Z) || GameInput.Down(Key.X) ||
                                            GameInput.Down(Key.Digit1) || GameInput.Down(Key.Digit2) || GameInput.Down(Key.Digit3)))
                {
                    _room.ShowMessage(Loc.T("여기선 스킬·아이템을 쓸 수 없다"));
                    return;
                }
            }

            // 레벨업 카드를 숫자키로 고른 바로 그 프레임엔 같은 키가 퀵슬롯으로도 읽히지 않게.
            var choseCardThisFrame = Levels.LastChoiceFrame == Time.frameCount;
            for (var slot = 0; slot < Inventory.QuickSlotCount && !choseCardThisFrame; slot++)
            {
                var key = slot == 0 ? Key.Digit1 : slot == 1 ? Key.Digit2 : Key.Digit3;
                if (!GameInput.Down(key))
                    continue;
                var item = Inventory.QuickSlot(slot);
                if (item.HasValue && Inventory.Has(item.Value))
                    SelectItem(item.Value);
                else
                    _room.ShowMessage(Loc.F("퀵슬롯 {0}이 비어 있다 (I: 인벤토리)", slot + 1));
                return;
            }

            if (AimingItem.HasValue)
            {
                if (GameInput.Down(Key.Q) || GameInput.Down(Key.E))
                    AimingItem = null; // 스킬 키를 누르면 아이템 고르기 취소(아래에서 스킬 처리)
                else if (direction.HasValue)
                {
                    var item = AimingItem.Value;
                    AimingItem = null;
                    if (!TryUseItem(item, direction.Value))
                        _room.ShowMessage(Loc.T("그쪽으로는 쓸 수 없다"));
                    return;
                }
                else
                    return; // 방향 고르는 중
            }

            if (GameInput.Down(Key.Q) && !IsAimingDash && TutorialStage.Blocks(Tutorial.Act.Dash, _room))
                return; // 튜토리얼 - 안내에 없는 행동(대시 조준을 끄는 건 된다)
            if (GameInput.Down(Key.E) && TutorialStage.Blocks(Tutorial.Act.Spin, _room))
                return;

            if (GameInput.Down(Key.R) && !IsAimingDash && CanDashReturn)
            {
                TryDashReturn(); // 특성 "되돌아오기"(11-02 사용자 - 예전엔 Q를 한 번 더, 이제 R)
                return;
            }

            if (Endless.Active) // 무한 모드 스킬 Z·X
                for (var s = 0; s < EndlessSkills.SlotCount; s++)
                    if (GameInput.Down(EndlessSkills.KeyFor(s)))
                    {
                        IsAimingDash = false;
                        EndlessSkills.TryUse(this, _room, s);
                        return;
                    }

            if (GameInput.Down(Key.Q))
            {
                if (IsAimingDash)
                    IsAimingDash = false;
                else if (RootedTurns > 0)
                    _room.ShowMessage(Loc.T("거미줄에 묶여 대시할 수 없다!"));
                else if (DashCooldown > 0)
                    _room.ShowMessage(Loc.F("대시는 {0}턴 뒤에 쓸 수 있다", DashCooldown));
                else
                    IsAimingDash = true;
                return;
            }

            if (GameInput.Down(Key.E))
            {
                IsAimingDash = false;
                if (SpinCooldown > 0)
                    _room.ShowMessage(Loc.F("회전 베기는 {0}턴 뒤에 쓸 수 있다", SpinCooldown));
                else if (!TrySpin())
                    _room.ShowMessage(Loc.T("주변에 적이 없다"));
                return;
            }

            if (IsAimingDash)
            {
                if (direction.HasValue)
                {
                    IsAimingDash = false;
                    if (!TryDash(direction.Value))
                        _room.ShowMessage(Loc.T("그쪽으로는 대시할 수 없다"));
                }
                else if (_dashChaining && GameInput.Down(Key.Space))
                    StopDashChain(); // 연속 대시 중 대기 키 = 연속 대시 그만(턴은 안 쓴다, 11-02 사용자)
                return; // 방향 고르는 중엔 대기 키도 무시
            }

            if (direction.HasValue)
                TryAct(direction.Value);
            else if (GameInput.Down(Key.Space) && !TutorialStage.Blocks(Tutorial.Act.Wait, _room))
                Wait(); // 스페이스바 = 제자리 대기(한 턴 넘기기)
        }

        /// <summary>F - 주변 8칸의 NPC와 대화(턴 소모 없음). 방향 고르기 중이면 취소하고 연다.</summary>
        /// <summary>퍼즐이 직접 처리한 행동도 한 턴으로 친다(쿨타임·재생·몹 턴·퍼즐 턴 끝).</summary>
        public void ConsumeTurn()
        {
            BeginAction();
            EndTurn();
        }

        private void TryAct(Vector2Int direction)
        {
            if (_room.Puzzle != null && _room.Puzzle.HandleAct(direction))
                return; // 얼음 미끄럼·상자 밀기처럼 퍼즐이 이동을 직접 처리

            var targetPos = GridPos + direction;

            if (_room.IsGolemCrystal(targetPos))
            {
                BeginAction(); // 이것도 한 턴 - 쿨타임·속박·면역이 같이 줄어야 한다(퍼즐 ConsumeTurn과 같게)
                _room.BreakGolemCrystal(targetPos); // 3층 골렘 수정 - 붙어서 그쪽으로 움직이면 한 번에 깬다(안 깨면 폭발)
                PlayLog.Act("기믹조작");
                PlayAttackFlash(direction);
                EndTurn();
                return;
            }

            if (_room.IsLightMirror(targetPos))
            {
                BeginAction(); // 이것도 한 턴 - 쿨타임·속박·면역이 같이 줄어야 한다(퍼즐 ConsumeTurn과 같게)
                _room.RotateLightMirror(targetPos); // 10층 빛 단계 거울 - 붙어서 그쪽으로 움직이면 /·\가 바뀐다
                PlayLog.Act("기믹조작");
                PlayAttackFlash(direction);
                EndTurn();
                return;
            }

            if (_room.IsOgreHole(targetPos))
            {
                BeginAction(); // 이것도 한 턴 - 쿨타임·속박·면역이 같이 줄어야 한다(퍼즐 ConsumeTurn과 같게)
                _room.FillOgreHole(targetPos); // 2층 오우거 바닥 구멍 - 붙어서 그쪽으로 움직이면 한 턴 써서 메운다
                PlayLog.Act("기믹조작");
                PlayAttackFlash(direction);
                EndTurn();
                return;
            }

            if (!Map.IsInBounds(targetPos) || Map.IsWall(targetPos))
            {
                _room.TryViewMuralAt(targetPos); // 벽화의 방 - 벽화에 부딪히면 큰 그림(10-28 F 키 대신)
                return; // 방 끝/벽 방향으로 헛눌러도 턴 소모 없음 - 로그라이크 관례.
            }

            var occupant = Map.GetActorAt(targetPos);

            if (occupant is NpcActor npc)
            {
                // 10-28 사용자 - F 키 대신 몬스터 때리듯 부딪히면 대화(턴 소모 없음)
                IsAimingDash = false;
                AimingItem = null;
                npc.Talk(this);
                return;
            }

            if (!(occupant is EnemyActor) && TutorialStage.Blocks(Tutorial.Act.Move, _room))
                return; // 튜토리얼 - 지금 안내는 이동이 아니다(턴 소모 없음)

            if (RootedTurns > 0 && !(occupant is EnemyActor))
            {
                _room.ShowMessage(Loc.T("거미줄에 묶여 움직일 수 없다! (공격·회전 베기·대기는 가능)"));
                return; // 턴 소모 없음
            }

            if (occupant is EnemyActor enemy)
            {
                if (TutorialStage.Blocks(Tutorial.Act.Attack, _room))
                    return; // 튜토리얼 - 아직 공격 차례가 아니다(턴 소모 없음)
                BeginAction();
                PlayLog.Act("공격");
                PlayAttackFlash(direction);
                if (StrikeEnemy(enemy, direction, 1f, style: AttackStyle.Normal))
                    return; // 다음 방/승리 전환은 이미 끝났다 - 새 방 몹은 이번 턴엔 안 움직인다.
                if (NormalAttackRelicHits(targetPos, direction))
                    return;
            }
            else if (occupant is RoomEventActor ev)
            {
                // 이벤트 칸 - 발동시키고 그 칸으로 이동(한 턴 소모). 피의 제단처럼 고르는 창이 뜨면 칸이 남아 있고 턴도 안 쓴다
                // (예전엔 창이 떠 있는 동안 몹이 한 번 움직였다).
                if (!_room.TriggerEvent(ev))
                    return;
                BeginAction();
                Map.MoveActor(this, targetPos);
            }
            else if (occupant == null || occupant is DecoyActor)
            {
                BeginAction();
                PlayLog.Act("이동");
                if (occupant is DecoyActor decoy) // 내 허수아비(미끼·망령의 깃발)는 자리를 바꿔 지나간다(10-27 사용자)
                {
                    var from = GridPos;
                    Map.RemoveActor(decoy);
                    Map.MoveActor(this, targetPos);
                    Map.PlaceActor(decoy, from);
                }
                else
                    Map.MoveActor(this, targetPos);
                if (_room.TryUseExit(targetPos))
                    return; // 다음 방으로 넘어감 - 새 방 몹은 이번 턴에 안 움직인다
                _room.CheckPlayerCrack(); // 2층 오우거 균열 - 밟으면 묶인다
                _room.CheckSlimePuddle(); // 4층 슬라임 킹 점액 - 밟으면 한 턴 묶인다
                _room.Puzzle?.PlayerMoved(targetPos); // 룬·보물 찾기처럼 밟은 칸에 반응하는 퍼즐
            }
            else
            {
                return; // 다른 종류의 점유자는 없다(플레이어는 하나뿐) - 안전망.
            }

            EndTurn();
        }

        /// <summary>몹 하나를 공격력 × damageRate로 때린다(치명타/흡혈/처치 보상 포함). 그 처치로 방이 넘어갔으면 true -
        /// 호출부는 곧바로 끝내야 한다(새 방 몹이 이번 턴에 움직이면 안 됨).</summary>
        /// 방패병 정면(지금 서 있는 칸이 방패가 보는 칸)이면 피해가 ShieldFrontDamageRate배 - 회전 베기만 ignoreShield로 무시한다.
        /// 흡혈은 일반 공격(방향키로 때리기)에만 - 스킬(대시/회전 베기)은 흡혈 없음(사용자 결정: 회전 베기가 몹마다 흡혈해서
        /// 일반 방에서 맞는 만큼 회복해 버렸다).
        private bool StrikeEnemy(EnemyActor enemy, Vector2Int direction, float damageRate, bool ignoreShield = false, bool isSkill = false,
            AttackStyle style = AttackStyle.Other)
        {
            if (enemy.TryReadAttack(style, _room)) // 기억하는 기사의 간파 - 같은 공격을 연달아 쓰면 피한다
            {
                BreakSmoke();
                return false;
            }
            var raw = Stats.RollAttackDamage(out var isCritical);
            var firstStrike = 1f;
            if (_firstStrikeReady) // 유물 "기습 단검" - 방마다 첫 타격 피해 1.5배(치명타와 따로 곱한다)
            {
                _firstStrikeReady = false;
                firstStrike = Relics.FirstStrikeDamage;
            }
            if (isCritical && Relics.Has(RelicType.SniperEye)) // 유물 "저격수의 조준경" - 치명타 피해 +50%p
            {
                Relics.Mark(RelicType.SniperEye);
                raw *= (Stats.CriticalDamageMultiplier + Relics.SniperCritDamageBonus) / Stats.CriticalDamageMultiplier;
            }
            var berserk = Relics.Has(RelicType.Berserker) && Stats.CurrentHealth <= Stats.MaxHealth * Relics.BerserkerThreshold
                ? 1f + Relics.BerserkerBonus : 1f; // 유물 "광전사의 가면"
            var executioner = Relics.Has(RelicType.Executioner) && !enemy.IsBoss ? Relics.ExecutionerDamage : 1f; // 유물 "추수의 낫" - 일반 몹 피해 증가
            var eliteHunter = Relics.Has(RelicType.EliteHunter) && (enemy.IsElite || enemy.IsMimic) ? Relics.EliteHunterDamage : 1f; // 유물 "현상금 수배서"
            var snare = Relics.Has(RelicType.SnareHunter) && enemy.IsSnared ? Relics.SnareHunterDamage : 1f; // 유물 "덫꾼의 올가미"
            if (berserk > 1f) Relics.Mark(RelicType.Berserker);
            if (executioner > 1f) Relics.Mark(RelicType.Executioner);
            if (eliteHunter > 1f) Relics.Mark(RelicType.EliteHunter);
            if (snare > 1f) Relics.Mark(RelicType.SnareHunter);
            if (firstStrike > 1f) Relics.Mark(RelicType.FirstStrike);
            var damage = raw * damageRate * enemy.DamageTakenMultiplier * berserk * executioner * firstStrike * eliteHunter * snare
                * Relics.StoppedWatchMultiplier // 유물 "멈춘 회중시계"
                * WeaponEffectMultiplier(enemy, countCombo: !isSkill)
                * Curses.DamageDealtMultiplier // 저주 계약(분노·메마름)
                * RunBuffs.DamageDealtMultiplier; // 방 이벤트(숫돌·피의 제단)
            damage = EndlessBoons.AdjustDamageDealt(enemy, damage); // 무한 모드 유물·특성
            var blocked = !ignoreShield && enemy.IsShieldFront(GridPos);
            if (blocked)
            {
                damage *= EnemyActor.ShieldFrontDamageRate;
                ShieldBlockCount++;
            }
            var countered = enemy.IsGuarding; // 반격병 반격 자세 - 일반 공격·대시·회전 베기 모두 막고 되받아친다
            if (countered)
            {
                damage *= EnemyActor.SentinelGuardDamageRate;
                blocked = true;
            }
            enemy.Stats.TakeDamage(damage);
            if (enemy.IsBoss && enemy.DamageTakenMultiplier <= 0f)
                DamagePopup.SpawnText(enemy.transform.position, Loc.T("무적"), new Color(0.7f, 0.75f, 0.85f)); // 기믹 중 보스(11-02 무적)
            else
                DamagePopup.Spawn(enemy.transform.position, damage, blocked ? new Color(0.6f, 0.65f, 0.75f) : Color.white, isCritical && !blocked);
            HitFeedback.OnPlayerHitEnemy(this, enemy, direction, isCritical, blocked, isSkill);
            OnAttackedEnemy?.Invoke(enemy);
            BreakSmoke(); // 때리는 순간 연막이 걷힌다(일반 공격·대시·회전 베기 공통)
            if (!isSkill)
                Stats.Heal(damage * Stats.EffectiveLifeSteal); // 흡혈 카드(최대 50%)

            if (countered)
                enemy.CounterAttack(this, _room);
            if (!enemy.Stats.IsDead)
                return false;

            return ClaimKill(enemy);
        }

        // ---- 유물 "그림자 망토"(10-29 사용자) - 대시로 벤 몹에게 그 대시 피해의 75%가 그림자로 한 번 더.
        // 11-02 사용자: 맞고 살아남은 몹에 그림자가 붙어 있는 게 보이고(ShadowEchoMark), 내 "다음 행동"이 끝나는 순간(EndTurn, 몹 턴 전) 그림자들이 같이 벤다.
        // 예전엔 대시한 그 몹 턴이 끝날 때 바로 들어갔다. Armed = 다음 행동에서 터질 준비가 됐다(그 대시 행동 안에서 붙은 그림자는 아직). ----
        private sealed class ShadowEcho
        {
            public EnemyActor Enemy;
            public float Damage;
            public bool Armed;
            public GameObject Mark;
        }

        private readonly List<ShadowEcho> _shadowEchoes = new List<ShadowEcho>();

        private static readonly Color ShadowEchoColor = new Color(0.55f, 0.35f, 0.95f);

        /// <summary>그림자 걸음 예약 - 벤 몹에 보랏빛 그림자가 달라붙는다(다음 행동 때 ResolveShadowEchoes에서 다시 벤다).</summary>
        private void AddShadowEcho(EnemyActor target, float damage)
        {
            var echo = new ShadowEcho { Enemy = target, Damage = damage };
            _shadowEchoes.Add(echo);
            if (!HitFeedback.Enabled || target == null)
                return;
            PlayShadowMarkFx(target.transform.position, target);
            echo.Mark = CreateShadowMark(target);
        }

        /// <summary>몹에 붙어 따라다니는 그림자 - 플레이어 실루엣을 반투명 보라로, 몹 왼쪽 위에 살짝 겹쳐서. 터지거나 몹이 죽으면 사라진다.</summary>
        private GameObject CreateShadowMark(EnemyActor target)
        {
            if (_renderer == null || _renderer.sprite == null)
                return null;
            var go = new GameObject("ShadowEchoMark");
            go.transform.SetParent(target.transform, false);
            go.transform.localPosition = new Vector3(-0.22f, 0.12f, -0.05f);
            var size = GridConstants.CellSize * 0.85f / Mathf.Max(0.01f, target.transform.lossyScale.x);
            var mat = SilhouetteMaterial;
            if (mat == null)
            {
                // 실루엣 셰이더가 없으면 예전처럼 보라를 곱한 반투명 그림
                var r = VisualUtil.CreateSpriteVisual(go, _renderer.sprite, size, sortingOrder: 6);
                r.color = new Color(0.6f, 0.45f, 1f, 0.55f);
                go.AddComponent<ShadowMarkBob>();
                return go;
            }
            go.transform.localScale = new Vector3(size, size, 1f);
            // 11-02 사용자 시안(shadow_mark_compare.gif) - 짙은 보라 실루엣 + 일렁이는 밝은 테두리 + 빛나는 눈 + 발치 그림자 연기
            var sprite = _renderer.sprite;
            var texel = 1f / Mathf.Max(1f, sprite.rect.width); // 그림 1칸(스프라이트 전체가 1유닛)
            var outlines = new SpriteRenderer[4];
            var offsets = new[] { Vector2.left, Vector2.right, Vector2.up, Vector2.down };
            for (var i = 0; i < 4; i++)
                outlines[i] = SilhouettePart(go.transform, "Outline", sprite, mat, offsets[i] * texel, 5, new Color(0.75f, 0.55f, 1f, 1f));
            SilhouettePart(go.transform, "Body", sprite, mat, Vector2.zero, 6, new Color(0.3f, 0.15f, 0.55f, 0.93f));
            foreach (var x in new[] { -0.045f, 0.015f }) // 머리 높이 눈 두 개
            {
                var eye = new GameObject("Eye");
                eye.transform.SetParent(go.transform, false);
                eye.transform.localPosition = new Vector3(x, 0.17f, -0.02f);
                VisualUtil.CreateSquareVisual(eye, new Color(1f, 0.94f, 1f), texel * 2.5f, sortingOrder: 7);
            }
            go.AddComponent<ShadowMarkBob>().Outlines = outlines;
            return go;
        }

        private static SpriteRenderer SilhouettePart(Transform parent, string name, Sprite sprite, Material mat, Vector2 offset, int order, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(offset.x, offset.y, 0f);
            var r = go.AddComponent<SpriteRenderer>();
            r.sprite = sprite;
            r.sharedMaterial = mat;
            r.color = color;
            r.sortingOrder = order;
            return r;
        }

        private static Material _silhouetteMaterial;

        /// <summary>그림의 알파만 쓰고 색은 SpriteRenderer.color 한 색으로 칠하는 재질 - 글자(TextMesh)용 기본 셰이더라 빌드에 늘 들어 있다.</summary>
        private static Material SilhouetteMaterial
        {
            get
            {
                if (_silhouetteMaterial != null)
                    return _silhouetteMaterial;
                var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                var shader = font != null && font.material != null ? font.material.shader : Shader.Find("GUI/Text Shader");
                if (shader != null)
                    _silhouetteMaterial = new Material(shader);
                return _silhouetteMaterial;
            }
        }

        /// <summary>붙어 있는 그림자 - 숨 쉬듯 흔들리고, 테두리가 밝아졌다 어두워지고, 발치에서 그림자 연기가 피어오른다.</summary>
        private sealed class ShadowMarkBob : MonoBehaviour
        {
            public SpriteRenderer[] Outlines;
            private SpriteRenderer _r;
            private Vector3 _base;
            private float _phase;
            private float _smokeTimer;

            private void Start()
            {
                _r = GetComponent<SpriteRenderer>();
                _base = transform.localPosition;
                _phase = UnityEngine.Random.value * 6f;
            }

            private void Update()
            {
                var t = Time.time * 3f + _phase;
                transform.localPosition = _base + new Vector3(0f, Mathf.Sin(t) * 0.03f, 0f);
                if (Outlines == null)
                {
                    if (_r != null)
                        _r.color = new Color(0.6f, 0.45f, 1f, 0.42f + 0.18f * Mathf.Sin(t * 1.3f));
                    return;
                }
                var pulse = 0.5f + 0.5f * Mathf.Sin(t * 2f);
                var c = new Color(0.6f + 0.3f * pulse, 0.4f + 0.25f * pulse, 1f, 1f);
                foreach (var o in Outlines)
                    if (o != null)
                        o.color = c;
                if (!HitFeedback.Enabled || (_smokeTimer -= Time.deltaTime) > 0f)
                    return;
                _smokeTimer = 0.12f;
                var puff = new GameObject("ShadowSmoke");
                puff.transform.position = transform.position + new Vector3(UnityEngine.Random.Range(-0.22f, 0.22f), -0.3f, -0.03f);
                VisualUtil.CreateSquareVisual(puff, new Color(0.3f, 0.17f, 0.55f, 0.65f), 0.07f, sortingOrder: 5);
                puff.AddComponent<ShadowSmoke>();
            }
        }

        /// <summary>그림자 연기 한 점 - 위로 0.4칸쯤 떠오르며 작아지고 흐려진다.</summary>
        private sealed class ShadowSmoke : MonoBehaviour
        {
            private const float Life = 0.8f;
            private float _age;
            private SpriteRenderer _r;
            private float _size;

            private void Start()
            {
                _r = GetComponent<SpriteRenderer>();
                _size = transform.localScale.x;
            }

            private void Update()
            {
                _age += Time.deltaTime;
                var k = _age / Life;
                if (k >= 1f)
                {
                    Destroy(gameObject);
                    return;
                }
                transform.position += new Vector3(0f, 0.5f * Time.deltaTime, 0f);
                transform.localScale = Vector3.one * _size * (1f - k * 0.6f);
                if (_r != null)
                    _r.color = new Color(0.3f, 0.17f, 0.55f, 0.65f * (1f - k));
            }
        }

        private static void RemoveMark(ShadowEcho echo)
        {
            if (echo.Mark != null)
                Destroy(echo.Mark);
            echo.Mark = null;
        }

        /// <summary>방을 옮기거나 새 시도 - 붙어 있던 그림자를 전부 지운다.</summary>
        private void ClearShadowEchoes()
        {
            foreach (var echo in _shadowEchoes)
                RemoveMark(echo);
            _shadowEchoes.Clear();
        }

        /// <summary>그림자 걸음 - 벤 순간(보랏빛 그림자 갈라짐 + 플레이어 실루엣이 달라붙음). 테스트 메뉴 "그림자 망토 이펙트 캡처"도 이걸 부른다.</summary>
        public void PlayShadowMarkFx(Vector3 position, EnemyActor enemy = null)
        {
            // 11-02 사용자 "어두운 방에서 잘 안 보인다" - 밝은 보라로, 실루엣 더 진하게, 몹이 보랏빛으로 번쩍 + 작은 파편
            // 11-09 고퀄: 용사 자리에서 그림자 덩어리가 몹에게 날아가 닿으면 그림자 형체가 나타남(Effects/hq_shadow_wisp → hq_shadow_split)
            var from = GridWorldPosition;
            if ((from - position).sqrMagnitude < 0.01f)
                from = position + Vector3.left * GridConstants.CellSize * 1.5f; // 테스트 캡처처럼 같은 자리면 왼쪽에서
            var flew = HeroLook.IsHq && Fx.Frames("hq_shadow_wisp").Length > 0 && Fx.Frames("hq_shadow_split").Length > 0
                && Fx.Projectile("hq_shadow_wisp", from, position, 1.5f, Mathf.Clamp(Vector3.Distance(from, position) / GridConstants.CellSize * 0.05f, 0.1f, 0.25f),
                    () => Fx.Play("hq_shadow_split", position, 1.5f, fps: 20f, sortingOrder: 6));
            if (!flew)
                Fx.Play("shadow_split", position, 1.2f, tint: new Color(0.8f, 0.6f, 1f, 1f), fps: 16f, sortingOrder: 6);
            if (_renderer != null)
                DeathBurst.SpawnGhost(_renderer.sprite, position, transform.localScale.x, new Color(0.7f, 0.55f, 1f, 0.65f));
            DeathBurst.Spawn(position, new Color(0.75f, 0.55f, 1f), count: 6, speed: 4f, size: 0.1f);
            if (enemy != null)
                ActorJuice.Get(enemy).Flash(new Color(0.8f, 0.6f, 1f));
        }

        /// <summary>그림자 망토 고퀄 그림(11-09) - 고퀄 그림체이고 그림이 있으면 틀고 true, 아니면 false(클래식 그림으로).</summary>
        private static bool HqShadowFx(string name, Vector3 position, float cells, int sortingOrder) =>
            HeroLook.IsHq && Fx.Frames(name).Length > 0 && Fx.Play(name, position, cells, fps: 20f, sortingOrder: sortingOrder) != null;

        // ---- 테스트 메뉴 "그림자 망토 이펙트 캡처" - 피해 없이 붙기 → 베기만 보여 준다 ----
        private GameObject _previewShadowMark;

        public void PreviewShadowMark(Vector3 position, EnemyActor enemy)
        {
            PlayShadowMarkFx(position, enemy);
            if (enemy != null)
                _previewShadowMark = CreateShadowMark(enemy);
        }

        public void PreviewShadowStrike(Vector3 position, EnemyActor enemy)
        {
            if (_previewShadowMark != null)
                Destroy(_previewShadowMark);
            PlayShadowStrikeFx(position, enemy);
        }

        /// <summary>그림자 걸음 - 다음 행동 때 다시 벨 때(실루엣 잔상 + 보라색 그림자 베기 + 연기 + 파편, 몹이 있으면 보랏빛 번쩍).</summary>
        public void PlayShadowStrikeFx(Vector3 position, EnemyActor enemy)
        {
            if (_renderer != null)
                DeathBurst.SpawnGhost(_renderer.sprite, position + new Vector3(-0.25f, 0.1f, 0f), transform.localScale.x, new Color(0.6f, 0.45f, 1f, 0.7f));
            // 보라색 전용 베기(Effects/shadow_slash - 치명타 베기를 보라로 다시 칠함, shadow_slash.py). 없으면 예전처럼 치명타 베기에 보라를 곱한다
            // 11-09 고퀄 = Effects/hq_shadow_slash(pixelfx 베기를 보라 그림자색으로, pfx_relic_fx.py)
            if (!HqShadowFx("hq_shadow_slash", position, 2f, 7) && Fx.Play("shadow_slash", position, 1.4f, fps: 20f, sortingOrder: 7) == null)
                Fx.Play("slash_crit", position, 1.4f, tint: ShadowEchoColor, fps: 20f, sortingOrder: 7);
            Fx.Play("death_smoke", position, 0.9f, tint: new Color(0.35f, 0.25f, 0.55f));
            DeathBurst.Spawn(position, ShadowEchoColor, count: 10, speed: 6f, size: 0.12f);
            if (enemy != null)
                ActorJuice.Get(enemy).Flash(ShadowEchoColor);
        }

        /// <summary>내 행동이 끝날 때(EndTurn, 몹 턴 전) - 준비된(지난 행동 때 붙은) 그림자들이 같이 벤다. 이번 행동에서 새로 붙은 그림자는
        /// 준비만 해 두고 다음 행동 때. 그새 죽은 몹의 그림자는 그냥 사라진다. 방이 넘어갔으면 true.</summary>
        private bool ResolveShadowEchoes()
        {
            if (_shadowEchoes.Count == 0)
                return false;
            var ready = _shadowEchoes.Where(e => e.Armed).ToList();
            _shadowEchoes.RemoveAll(e => e.Armed || e.Enemy == null || e.Enemy.Stats.IsDead);
            foreach (var echo in _shadowEchoes)
                echo.Armed = true; // 이번 행동에서 붙은 그림자 - 다음 행동 때
            foreach (var echo in ready)
            {
                RemoveMark(echo);
                var enemy = echo.Enemy;
                if (enemy == null || enemy.Stats.IsDead || !_room.Enemies.Contains(enemy))
                    continue; // 그새 죽었거나 방이 바뀌었다
                Relics.Mark(RelicType.ShadowStep);
                enemy.Stats.TakeDamage(echo.Damage);
                DamagePopup.Spawn(enemy.transform.position, echo.Damage, new Color(0.62f, 0.48f, 0.95f));
                if (HitFeedback.Enabled)
                    PlayShadowStrikeFx(enemy.transform.position, enemy); // 그림자가 보랏빛 칼날로 다시 벤다
                if (enemy.Stats.IsDead && ClaimKill(enemy))
                    return true;
            }
            return false;
        }

        /// <summary>죽은 몹을 플레이어가 잡은 것으로 처리(제거 + 처치 회복 + 경험치 + 골드/방 전환 + 가끔 아이템). 직접 때린 경우와
        /// 폭탄/반사 부적 공통. 방이 넘어갔으면 true.</summary>
        public bool ClaimKill(EnemyActor enemy)
        {
            if (Traits.Has(TraitType.SpinStorm) && (_spinHoldTurns > 0 || _spinActive) && _spinCount > 0
                && ++_spinStormKills >= Traits.SpinStormKillsPerTurn)
            {
                _spinStormKills = 0;
                _spinHoldTurns++; // 특성 "끝없는 회전" - 도는 동안 3마리 처치마다 회전 +1턴(마지막 바퀴에서 잡아도 이어진다)
                DamagePopup.SpawnText(transform.position + Vector3.up * 0.4f, Loc.T("회오리 +1"), new Color(0.7f, 0.9f, 1f));
            }
            EnemyKilled?.Invoke(enemy);
            HitFeedback.OnEnemyKilled(enemy);
            var blastTargets = CollectChainBlastTargets(enemy);
            var blastAt = enemy.GridWorldPosition; // 연쇄 뇌관 폭발 그림 자리(몹은 곧 지워진다)
            if (!enemy.IsBoss && !enemy.NoReward && ItemRng.NextDouble() < EquipmentEffects.MobDropChance + Relics.DropBonus)
            {
                var drop = Inventory.GiveRandomMissing();
                if (drop.HasValue)
                    _room.ShowMessage(Loc.F("{0}이(가) {1}을(를) 떨어뜨렸다!", enemy.DisplayName, ItemInfo.Name(drop.Value)));
            }
            Map.RemoveActor(enemy);
            if (enemy.Kind == EnemyKind.Splitter && !enemy.IsSplitChild)
                _room.SpawnSplitChildren(enemy); // 분열체는 죽으면 둘로 갈라진다(처치 처리 전에 - 방이 빈 걸로 안 치게)
            if (GlitchRoom.Active == GlitchRoom.Rule.Revive && !enemy.IsBoss && !enemy.IsGlitchRevived && !enemy.IsPuzzleMob)
                _room.SpawnGlitchRevive(enemy); // 오류방 - 한 번 되살아난다(처치 처리 전에)
            Destroy(enemy.gameObject);
            Stats.Heal(Stats.MaxHealth * Stats.EffectiveKillHeal); // 처치 회복 카드(상한 36%)
            if (Relics.Has(RelicType.BloodHunter) && !enemy.NoReward && Mark(RelicType.BloodHunter)) // 유물 "흡혈귀의 송곳니" - 졸개·분열 조각은 제외
                Stats.Heal(Stats.MaxHealth * Relics.BloodHunterHealRate);
            EndlessBoons.OnKill(this, enemy); // 무한 모드 유물(피의 왕관·전투의 열기)

            // 경험치도 골드처럼 StageScaling 배율을 곱한다(몹은 스테이지마다 세지는데 경험치만
            // 고정이면 뒤로 갈수록 레벨이 안 오름). 보스 처치 경험치는 스테이지 클리어 화면보다
            // 먼저 들어가야 해서 NotifyEnemyDefeated(보스면 곧바로 클리어 처리)보다 앞에서 준다.
            var baseExp = enemy.NoReward ? 0 : enemy.IsBoss ? ExpPerBossKill : ExpPerKill; // 졸개·분열 조각은 경험치 없음
            var repeat = enemy.IsBoss ? 1f : StageProgress.RepeatRewardMultiplier; // 반복 보상 감소(보스는 제외)
            Levels.AddExp(Mathf.RoundToInt(baseExp * StageScaling.RewardMultiplier(_room.RewardStage) * (1f + Stats.EffectiveExpBonus + Achievements.TitleExpBonus) * repeat)); // + 칭호

            if (!enemy.IsMinion)
                LobbyQuests.AddKill(); // 로비 안내자의 토벌 의뢰(누적 처치)
            Codex.Discover(Codex.MonsterKey(enemy));

            if (_room.NotifyEnemyDefeated(enemy))
                return true;
            return ResolveChainBlast(blastTargets, blastAt);
        }

        // ---- 유물 추가타 ----
        private bool _chainBlasting;

        /// <summary>유물 "연쇄 뇌관" - 일반 몹이 죽은 자리 주변 8칸의 살아있는 몹(제거되기 전에 모아둔다). 폭발로 죽은 몹은 다시 터지지 않는다.</summary>
        private List<EnemyActor> CollectChainBlastTargets(EnemyActor dead)
        {
            if (_chainBlasting || dead.IsBoss || !Relics.Has(RelicType.ChainBlast))
                return null;
            var list = new List<EnemyActor>();
            foreach (var d in Around8)
                if (Map.GetActorAt(dead.GridPos + d) is EnemyActor e && e != dead && !e.Stats.IsDead && !list.Contains(e))
                    list.Add(e); // 3x3 보스는 여러 칸이 걸쳐도 한 번만
            return list;
        }

        private bool ResolveChainBlast(List<EnemyActor> targets, Vector3 at)
        {
            if (targets == null || targets.Count == 0)
                return false;
            _chainBlasting = true;
            var played = false;
            try
            {
                foreach (var e in targets)
                {
                    if (e == null || e.Stats.IsDead)
                        continue;
                    // 칼이 안 통하는 몹(분신·거울상·포탑)과 보스 무적·단단함도 지킨다 - 다른 공격과 같은 배율
                    var damage = Stats.AttackPower * Relics.ChainBlastRate * e.DamageTakenMultiplier;
                    if (damage <= 0f)
                        continue;
                    if (!played)
                    {
                        played = true;
                        RelicFx("relic_chain", at, 3f, 4f); // 죽은 몹 자리 + 주변 8칸 불꽃 폭발
                    }
                    Relics.Mark(RelicType.ChainBlast);
                    e.Stats.TakeDamage(damage);
                    DamagePopup.Spawn(e.transform.position, damage, new Color(1f, 0.6f, 0.2f));
                    if (e.Stats.IsDead && ClaimKill(e))
                        return true;
                }
                return false;
            }
            finally
            {
                _chainBlasting = false;
            }
        }

        /// <summary>칸 좌표 → 그 칸 가운데 월드 위치(플레이어 그림 보정과 같은 기준).</summary>
        private Vector3 CellWorld(Vector2Int cell) =>
            GridWorldPosition + new Vector3(cell.x - GridPos.x, cell.y - GridPos.y, 0f) * GridConstants.CellSize;

        /// <summary>유물 추가 피해 전용 이펙트(11-09 사용자 "추가 데미지 주는 유물은 이펙트 따로") - 1칸 = 32px 그림.
        /// 클래식 = Effects/relic_*(손그림, cells 칸), 고퀄 = Effects/hq_relic_*(pixelfx, hqCells 칸). 봇·연출 끔이면 안 그린다.</summary>
        private static void RelicFx(string name, Vector3 at, float cells, float hqCells, float angle = 0f, int sortingOrder = 7)
        {
            if (!HitFeedback.Enabled) return;
            if (HeroLook.IsHq && Fx.Frames("hq_" + name).Length > 0)
                Fx.Play("hq_" + name, at, hqCells, angle, fps: 20f, sortingOrder: sortingOrder);
            else
                Fx.Play(name, at, cells, angle, fps: 20f, sortingOrder: sortingOrder);
        }

        /// <summary>일반 공격(방향키로 때리기) 직후 - 유물 "대지의 망치"(대상 상하좌우)와 "관통의 창날"(대상 뒤 1칸). 방이 넘어갔으면 true.</summary>
        private bool NormalAttackRelicHits(Vector2Int targetPos, Vector2Int direction)
        {
            // 방금 때린 몹(3x3 보스면 그 몸 칸들이 주변에 걸쳐 있다) - 같은 몹을 추가타로 다시 때리지 않는다
            var primary = Map.GetActorAt(targetPos) as EnemyActor;
            if (Relics.Has(RelicType.EchoBlade))
            {
                // 유물 "메아리 방울" - 일반 공격 3번째마다 한 번 더(스킬 취급이라 흡혈 없음). 죽인 공격도 센다(10-27 사용자 - 예전엔 살아남은
                // 공격만 세서 몹이 잘 죽는 일반 방에선 거의 안 터졌다). 3번째 공격으로 대상이 죽었으면 추가타를 다음 일반 공격에 붙인다.
                if (++_echoCount % Relics.EchoBladeEvery == 0)
                    _echoReady = true;
                if (_echoReady && primary != null && !primary.Stats.IsDead)
                {
                    _echoReady = false;
                    Relics.Mark(RelicType.EchoBlade);
                    RelicFx("relic_echo", CellWorld(targetPos), 1.5f, 2.25f); // 금빛 방울 물결 + 메아리 베기
                    if (StrikeEnemy(primary, direction, Relics.EchoBladeRate, isSkill: true))
                        return true;
                }
            }
            if (Relics.Has(RelicType.EarthHammer))
            {
                var struck = new HashSet<EnemyActor>();
                if (primary != null)
                    struck.Add(primary);
                foreach (var d in Around4)
                {
                    var p = targetPos + d;
                    if (p == GridPos || !(Map.GetActorAt(p) is EnemyActor e) || e.Stats.IsDead || !struck.Add(e))
                        continue;
                    if (struck.Count == (primary != null ? 2 : 1)) // 처음 맞힌 순간 한 번 - 대상 칸 충격 + 상하좌우 바위 가시
                        RelicFx("relic_hammer", CellWorld(targetPos), 3f, 4f, sortingOrder: 2);
                    Relics.Mark(RelicType.EarthHammer);
                    if (StrikeEnemy(e, d, Relics.EarthHammerSplashRate, ignoreShield: true, isSkill: true))
                        return true;
                }
            }
            if (Relics.Has(RelicType.PiercingSeal))
            {
                // 대상 몸 바로 뒤 칸(3x3 보스면 몸을 지나 그 너머)
                var behindPos = targetPos + direction;
                while (primary != null && GridMap.Occupies(primary, behindPos))
                    behindPos += direction;
                if (Map.GetActorAt(behindPos) is EnemyActor behind && behind != primary && !behind.Stats.IsDead && Mark(RelicType.PiercingSeal))
                {
                    // 창끝이 뒤 칸까지 꿰뚫음 - 그림 가운데 = 뒤 칸 바로 앞 경계(2칸 그림, 오른쪽을 보고 그림)
                    RelicFx("relic_pierce", CellWorld(behindPos) - new Vector3(direction.x, direction.y, 0f) * (GridConstants.CellSize * 0.5f), 2f, 3f, Fx.Angle(direction));
                    if (StrikeEnemy(behind, direction, Relics.PiercingRate, ignoreShield: true, isSkill: true))
                        return true;
                }
            }
            return false;
        }

        /// <summary>대시 미리보기 - dir 방향으로 최대 DashRange칸, 벽/방 끝/이벤트 칸 앞에서 멈추고, 몹을 만나면 그 앞에서
        /// 멈춰 그 몹을 때린다. 한 칸도 못 가고 때릴 몹도 없으면 false(봇도 같은 계산을 쓴다).</summary>
        public bool PreviewDash(Vector2Int dir, out Vector2Int landing, out EnemyActor hit) =>
            PreviewDash(dir, out landing, out hit, out _);

        /// <summary>passed = 유물 "돌진의 뿔"일 때 뚫고 지나가며 벨 몹들(가는 길 순서, 첫 몹 = hit). 돌진의 뿔이면 몹을 지나 방 끝/벽/다른 칸 앞까지
        /// 가서 마지막 빈칸에 내려선다(몹 칸엔 안 내려섬).</summary>
        public bool PreviewDash(Vector2Int dir, out Vector2Int landing, out EnemyActor hit, out List<EnemyActor> passed) =>
            PreviewDashFrom(GridPos, dir, out landing, out hit, out passed);

        /// <summary>start에서 dir로 대시했을 때 - 특성 "분신 대시"의 분신 길도 같은 규칙(돌진의 뿔 포함)으로 잰다.</summary>
        private bool PreviewDashFrom(Vector2Int start, Vector2Int dir, out Vector2Int landing, out EnemyActor hit, out List<EnemyActor> passed)
        {
            passed = null;
            if (DashPierces)
            {
                landing = start;
                hit = null;
                passed = new List<EnemyActor>();
                var at = start;
                for (var i = 0; i < DashRange; i++)
                {
                    var next = at + dir;
                    if (!Map.IsInBounds(next) || Map.IsWall(next))
                        break;
                    var occupant = Map.GetActorAt(next);
                    if (occupant is EnemyActor e)
                    {
                        if (!e.Stats.IsDead && !passed.Contains(e))
                            passed.Add(e);
                    }
                    else if (occupant != null && !(occupant is DecoyActor))
                        break;
                    at = next;
                    if (occupant == null)
                        landing = next;
                }
                hit = passed.Count > 0 ? passed[0] : null;
                return landing != start || hit != null;
            }
            landing = start;
            hit = null;
            var cursor = start;
            for (var i = 0; i < DashRange; i++)
            {
                var next = cursor + dir;
                if (!Map.IsInBounds(next) || Map.IsWall(next))
                    break;
                var occupant = Map.GetActorAt(next);
                if (occupant is EnemyActor e && !e.Stats.IsDead)
                {
                    if (cursor == landing) // 허수아비 바로 너머의 몹은 못 친다(내려설 칸이 몹 옆이 아니다)
                        hit = e;
                    break;
                }
                cursor = next;
                if (occupant is DecoyActor)
                    continue; // 허수아비는 뛰어넘는다 - 그 칸엔 내려서지 않는다
                if (occupant != null)
                    break;
                landing = next;
            }
            return landing != start || hit != null;
        }

        /// <summary>대시를 쓰면 걸리는 쿨타임(장비·유물 감소 포함) - 6층 포위 폭발 간격도 이걸 기준으로 한다(BossBrain).</summary>
        public static int DashCooldownMax => Mathf.Max(1, DashCooldownTurns - EquipmentEffects.SkillCooldownReduction // 반지 "민첩"
            - (Relics.Has(RelicType.Gale) ? Relics.GaleDashCooldownReduction : 0) // 유물 "질풍 장화"
            - EndlessBoons.DashCooldownCut); // 무한 특성 "재빠른 발"

        // ---- 특성 "되돌아오기"(11-02 사용자) - 대시 바로 다음 행동(Traits.DashReturnTurns)에 R을 누르면 대시를 시작한 자리로 돌아온다.
        // 한 턴을 쓰고, 가는 길엔 공격 없음. 시작 자리가 막혔거나 묶였으면 못 돌아온다. 다른 방(새 GridMap)으로 넘어가면 사라진다. ----
        private Vector2Int _dashReturnPos;
        private GridMap _dashReturnMap;
        private int _dashReturnTurns;

        /// <summary>지금 R을 누르면 되돌아오기가 되는지(HUD 대시 칸이 되돌아오기 그림·R로 바뀐다).</summary>
        public bool CanDashReturn => _dashReturnTurns > 0 && _dashReturnMap == Map && _dashReturnPos != GridPos;

        private bool TryDashReturn()
        {
            if (RootedTurns > 0)
            {
                _room.ShowMessage(Loc.T("거미줄에 묶여 돌아갈 수 없다!"));
                return false;
            }
            if (!Map.IsWalkable(_dashReturnPos))
            {
                _room.ShowMessage(Loc.T("돌아갈 자리가 막혀 있다"));
                return false;
            }
            BeginAction();
            PlayLog.Act("되돌아오기");
            _dashReturnTurns = 0;
            var from = transform.position;
            Map.MoveActor(this, _dashReturnPos);
            HitFeedback.OnDash(this, from);
            _room.CheckPlayerCrack();
            _room.CheckSlimePuddle();
            _room.Puzzle?.PlayerMoved(GridPos);
            EndTurn();
            return true;
        }

        /// <summary>연속 대시를 여기서 끝낸다 - 조준을 풀고 쿨타임(턴은 안 쓴다).</summary>
        private void StopDashChain()
        {
            _dashChaining = false;
            IsAimingDash = false;
            DashCooldown = DashCooldownMax;
            _room.ShowMessage(Loc.T("연속 대시를 멈췄다"));
        }

        // ---- 특성 "연속 대시"(대시 3, 11-02 사용자 "3번 연속 대시") ----
        private bool _inDash;          // TryDash 안의 BeginAction - 연속 대시를 끊지 않게
        private bool _dashChaining;    // 연속 대시 중(다음 행동이 대시면 이어진다)
        private int _dashChainLeft;    // 이어서 더 쓸 수 있는 대시 수

        // ---- 특성 "대시 파동"(대시 4, 11-02 사용자 "대시한 방향으로 3줄에 대시 데미지") - 대시로 지나온 길(출발 다음 칸 ~ 내려선 자리)과 그 양옆 줄,
        // 폭 3줄 안의 몹에게 공격력 × Traits.DashWaveDamageRate(대시와 같은 100%). 대시 본타로 이미 벤 몹·같은 몹은 한 번(3x3 보스도). 방이 넘어갔으면 true. ----
        private bool DashWave(Vector2Int start, Vector2Int dir, ICollection<EnemyActor> alreadyHit)
        {
            if (GridPos == start)
                return false; // 제자리 대시(바로 앞 몹만 침) - 지나온 길이 없다
            var struck = new HashSet<EnemyActor>(alreadyHit);
            var side = new Vector2Int(-dir.y, dir.x);
            var angle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;
            for (var cell = start + dir; ; cell += dir)
            {
                foreach (var c in new[] { cell, cell + side, cell - side })
                {
                    if (!Map.IsInBounds(c) || Map.IsWall(c))
                        continue;
                    // 11-03 사용자 - 칸마다 띄우던 반원(기본 공격 slash 빌려 쓰기)은 뺐다. 다시 넣으려면:
                    // if (HitFeedback.Enabled && c != GridPos) Fx.Play("slash", new Vector3(c.x, c.y, 0f) * GridConstants.CellSize, 1.1f, angle, fps: 22f, sortingOrder: 6);
                    if (!(Map.GetActorAt(c) is EnemyActor e) || e.Stats.IsDead || !struck.Add(e))
                        continue;
                    var before = e.Stats.CurrentHealth;
                    if (StrikeEnemy(e, dir, Traits.DashWaveDamageRate, isSkill: true))
                        return true;
                    // 11-09 사용자 "붙게해볼래" - 파동에 맞고 산 몹에도 그림자 망토 그림자가 붙는다(본타와 같은 75%)
                    if (Relics.Has(RelicType.ShadowStep) && !e.Stats.IsDead && before > e.Stats.CurrentHealth)
                        AddShadowEcho(e, (before - e.Stats.CurrentHealth) * Relics.ShadowStepEchoRate);
                }
                if (cell == GridPos || (cell - start).sqrMagnitude > (GridPos - start).sqrMagnitude)
                    break; // 내려선 자리까지
            }
            return false;
        }

        /// <summary>12-01 고대 대시 파동 "회오리 내파" - 폭 3줄 범위에서 살아남은 몹(같은 몹은 한 번)을 길 가운데로 빨아들였다 튕겨 내는 연출. 전투는 안 건드림.</summary>
        private void DashVortex(Vector2Int start, Vector2Int landing, Vector2Int dir)
        {
            var side = new Vector2Int(-dir.y, dir.x);
            var cells = Mathf.Max(Mathf.Abs(landing.x - start.x), Mathf.Abs(landing.y - start.y));
            var seen = new HashSet<EnemyActor>();
            var mobs = new List<EnemyActor>();
            for (var step = 1; step <= cells; step++)
                for (var lane = -1; lane <= 1; lane++)
                {
                    var c = start + dir * step + side * lane;
                    if (Map.IsInBounds(c) && Map.GetActorAt(c) is EnemyActor e && !e.Stats.IsDead && seen.Add(e))
                        mobs.Add(e);
                }
            var center = (new Vector3(start.x, start.y, 0f) + new Vector3(landing.x, landing.y, 0f)) * (0.5f * GridConstants.CellSize);
            HitFeedback.OnDashVortex(this, center, mobs);
        }

        // ---- 특성 "표식 폭발"(대시 5 대표, 11-02 사용자) - 대시로 친 몹에 표식이 하나씩 쌓이고 Traits.DashMarkCount개가 되면 터져
        // 공격력 × Traits.DashMarkDamageRate 추가 피해(표식은 처음부터). 분신 타격도 센다(11-03 사용자 - 보스 정면이면 대시 한 번에 3개 = 바로 터짐), 파동은 안 센다. 방을 옮기면 사라진다. ----
        private readonly Dictionary<EnemyActor, int> _dashMarks = new Dictionary<EnemyActor, int>();

        /// <summary>방이 넘어갔으면 true.</summary>
        private bool DashMark(EnemyActor target, Vector2Int dir)
        {
            if (target == null || target.Stats.IsDead)
                return false;
            _dashMarks.TryGetValue(target, out var marks);
            marks++;
            if (marks < Traits.DashMarkCount)
            {
                _dashMarks[target] = marks;
                target.DashMarks = marks; // 머리 위 표식 그림(StatusIcons)
                DamagePopup.SpawnText(target.transform.position + Vector3.up * 0.4f, Loc.F("표식 {0}/{1}", marks, Traits.DashMarkCount),
                    new Color(1f, 0.55f, 0.85f));
                return false;
            }
            _dashMarks.Remove(target);
            target.DashMarks = 0;
            DamagePopup.SpawnText(target.transform.position + Vector3.up * 0.4f, Loc.T("표식 폭발!"), new Color(1f, 0.4f, 0.75f));
            if (HitFeedback.Enabled)
            {
                Fx.Play("dashmark_burst", target.transform.position, target.IsBoss ? 2.6f : 1.4f, fps: 9f, sortingOrder: 8); // 6장 약 0.67초(11-03 사용자 "좀 더 천천히", 16 → 9) // 표식이 터지는 분홍 고리(그림 없으면 베기만)
                // 11-03 사용자 - 표식 터질 때 같이 띄우던 반원(slash_crit)은 뺐다(분홍 터짐 dashmark_burst만)
            }
            return StrikeEnemy(target, dir, Traits.DashMarkDamageRate, isSkill: true);
        }

        /// <summary>Q 대시 - 한 턴에 최대 3칸 이동, 가는 길에 몹이 있으면 그 앞까지 가서 한 대. 쓸 수 없으면 false(턴 소모 없음).</summary>
        private bool TryDash(Vector2Int dir)
        {
            if (DashCooldown > 0 || RootedTurns > 0 || !PreviewDash(dir, out var landing, out var hit, out var passed))
                return false;

            _inDash = true;
            BeginAction();
            _inDash = false;
            PlayLog.Act("대시");
            if (Relics.Has(RelicType.Gale)) Relics.Mark(RelicType.Gale);
            if (Traits.Has(TraitType.DashChain)) // 특성 "연속 대시" - 쿨타임 없이 Traits.DashChainCount번까지 이어서, 다른 행동을 하거나 다 쓰면 쿨타임
            {
                _dashChainLeft = _dashChaining ? _dashChainLeft - 1 : Traits.DashChainCount - 1;
                _dashChaining = _dashChainLeft > 0;
                DashCooldown = _dashChaining ? 0 : DashCooldownMax;
            }
            else
                DashCooldown = DashCooldownMax;
            var from = transform.position;
            var startPos = GridPos;
            LastSkill = AttackStyle.Dash;
            if (landing != GridPos)
                Map.MoveActor(this, landing);
            HitFeedback.OnDash(this, from, Traits.Has(TraitType.DashWave)); // 대시 파동이면 고퀄 폭 3줄 그림
            if (Traits.Has(TraitType.DashWave) && landing != startPos)
            {
                // 양옆 줄 그림자 용사 둘이 같이 돌진(11-03 사용자). 11-09 - 타격 전에 띄운다: 마지막 몹을 대시로 잡으면 방 클리어로
                // 여기서 바로 빠져나가 그림자가 안 나와 "일반 대시"처럼 보였다(사용자 "몹 한 마리 남았을 때 대시로 잡으면 일반 대시").
                var offset = GridWorldPosition - new Vector3(GridPos.x, GridPos.y, 0f) * GridConstants.CellSize;
                HitFeedback.OnDashWaveShadows(this, new Vector3(startPos.x, startPos.y, 0f) * GridConstants.CellSize + offset, GridWorldPosition,
                    new Vector3(-dir.y, dir.x, 0f) * GridConstants.CellSize);
            }
            if (Traits.Has(TraitType.DashWave) && landing != startPos) // 11-07 사용자 - 폭 3줄 범위 안 몹마다 발톱(치기 전 자리 기준, 그림 없는 등급은 안 뜸)
            {
                var waveCells = Mathf.Max(Mathf.Abs(landing.x - startPos.x), Mathf.Abs(landing.y - startPos.y));
                var waveSide = new Vector2Int(-dir.y, dir.x);
                var clawed = new HashSet<EnemyActor>(); // 3x3 보스는 한 번
                for (var waveStep = 1; waveStep <= waveCells; waveStep++)
                    for (var waveLane = -1; waveLane <= 1; waveLane++)
                    {
                        var wc = startPos + dir * waveStep + waveSide * waveLane;
                        if (!Map.IsInBounds(wc))
                            continue;
                        var wpos = new Vector3(wc.x, wc.y, 0f) * GridConstants.CellSize;
                        if (!Map.IsWall(wc)) // 11-07 사용자 "바닥에만 문양" - 벽 칸엔 바닥 불 문장을 안 깜
                            HitFeedback.OnDashWaveTile(wpos, waveStep, waveLane, waveCells);
                        if (Map.GetActorAt(wc) is EnemyActor ce && !ce.Stats.IsDead && clawed.Add(ce))
                            HitFeedback.OnDashWaveClaw(wpos, waveStep, waveCells, Fx.Angle(dir), waveLane);
                    }
            }
            if (hit == null && _room.TryUseExit(landing))
                return true;
            var clonePaths = Traits.Has(TraitType.DashClone) ? LaunchDashClones(startPos, dir) : null; // 분신 잔상은 타격 전에(피해는 아래, 출구로 나가면 안 띄움)
            _room.CheckPlayerCrack(); // 대시로 내려선 칸이 균열이면 묶인다
            _room.CheckSlimePuddle(); // 4층 슬라임 킹 점액 - 걸어서 밟을 때와 같게
            if (landing != startPos)
            {
                _room.Puzzle?.PlayerMoved(landing); // 룬·보물 찾기처럼 밟은 칸에 반응하는 퍼즐
                if (Traits.Has(TraitType.DashReturn))
                {
                    _dashReturnPos = startPos;
                    _dashReturnMap = Map;
                    _dashReturnTurns = Traits.DashReturnTurns;
                }
            }

            if (hit != null)
            {
                PlayAttackFlash(dir);
                if (passed != null && passed.Count > 1) // 둘 이상 뚫고 지나감
                    Relics.Mark(RelicType.ChargeHorn);
                foreach (var target in passed ?? new List<EnemyActor> { hit }) // 유물 "돌진의 뿔"이면 지나친 몹 전부
                {
                    if (target == null || target.Stats.IsDead)
                        continue;
                    var before = target.Stats.CurrentHealth;
                    if (StrikeEnemy(target, dir, 1f, isSkill: true, style: AttackStyle.Dash))
                        return true;
                    if (Relics.Has(RelicType.ShadowStep) && !target.Stats.IsDead && before > target.Stats.CurrentHealth)
                        AddShadowEcho(target, (before - target.Stats.CurrentHealth) * Relics.ShadowStepEchoRate); // 유물 "그림자 망토"
                    if (Traits.Has(TraitType.DashMark) && DashMark(target, dir))
                        return true;
                }
            }

            if (TyrantLanding(GridPos, hit, 1f))
                return true;

            if (Traits.Has(TraitType.DashWave) && DashWave(startPos, dir, passed ?? (hit != null ? new List<EnemyActor> { hit } : new List<EnemyActor>())))
                return true;

            if (clonePaths != null && DashClones(clonePaths))
                return true;

            if (Traits.Has(TraitType.DashWave) && landing != startPos && HitFeedback.HasVortex)
                DashVortex(startPos, landing, dir);

            if (_dashChaining)
                IsAimingDash = true; // 연속 대시 - Q를 다시 누를 필요 없이 방향키만(11-02 사용자). Q를 누르면 조준이 풀리고, 다른 행동을 하면 끊긴다

            EndTurn();
            return true;
        }

        /// <summary>유물 "폭군의 쇠군화" - 내려선 자리 주변 8칸(같은 몹은 한 번만). rate = 분신이면 분신 피해 배율. 방이 넘어갔으면 true.</summary>
        private bool TyrantLanding(Vector2Int at, EnemyActor hit, float rate)
        {
            if (!Relics.Has(RelicType.TyrantPlate))
                return false;
            var struck = new HashSet<EnemyActor>();
            if (hit != null)
                struck.Add(hit);
            foreach (var d in Around8)
            {
                if (!(Map.GetActorAt(at + d) is EnemyActor e) || e.Stats.IsDead || !struck.Add(e))
                    continue;
                if (struck.Count == (hit != null ? 2 : 1)) // 처음 맞힌 순간 한 번 - 착지 충격·달아오른 균열
                    RelicFx("relic_stomp", CellWorld(at), 3f, 4f, sortingOrder: 2);
                Relics.Mark(RelicType.TyrantPlate);
                if (StrikeEnemy(e, d, Relics.TyrantLandingRate * rate, ignoreShield: true, isSkill: true))
                    return true;
            }
            return false;
        }

        /// <summary>특성 "분신 대시"(11-02 사용자) - 대시를 시작한 자리에서 분신 둘이 대시 방향의 앞 대각선 두 갈래로 같이 돌진한다.
        /// 길·멈추는 규칙은 대시와 같고(돌진의 뿔이면 관통), 피해는 대시의 Traits.DashCloneDamageRate. 그림자 걸음·폭군의 갑주도 분신에 적용.
        /// 분신은 칸을 차지하지 않는 잔상이라 출구·퍼즐·균열엔 반응하지 않는다. 기억하는 기사는 분신 공격을 간파하지 못한다. 방이 넘어갔으면 true.</summary>
        private struct ClonePath
        {
            public Vector2Int Side, Landing;
            public EnemyActor Hit;
            public List<EnemyActor> Passed;
        }

        /// <summary>분신 길을 재고 잔상을 바로 띄운다(11-09 사용자 "분신 대시도 나가게" - 본체 타격 전에. 마지막 몹을 본체가 잡으면
        /// 방 클리어로 TryDash가 빠져나가 분신이 안 나왔다). 피해는 DashClones(paths)가 본체 타격 뒤에.</summary>
        private List<ClonePath> LaunchDashClones(Vector2Int start, Vector2Int dir)
        {
            var paths = new List<ClonePath>();
            var offset = GridWorldPosition - new Vector3(GridPos.x, GridPos.y, 0f) * GridConstants.CellSize;
            foreach (var side in new[] { dir + new Vector2Int(-dir.y, dir.x), dir + new Vector2Int(dir.y, -dir.x) }) // 대시 방향 앞 대각선 둘
            {
                if (!PreviewDashFrom(start, side, out var landing, out var hit, out var passed))
                    continue;
                var from = new Vector3(start.x, start.y, 0f) * GridConstants.CellSize + offset;
                var end = hit != null && landing == start ? start + side : landing; // 바로 옆 몹을 치면 그 칸까지 뻗는 잔상
                HitFeedback.OnDashClone(this, from, new Vector3(end.x, end.y, 0f) * GridConstants.CellSize + offset);
                paths.Add(new ClonePath { Side = side, Landing = landing, Hit = hit, Passed = passed });
            }
            return paths;
        }

        private bool DashClones(List<ClonePath> paths)
        {
            var rate = Traits.DashCloneDamageRate;
            foreach (var p in paths)
            {
                var side = p.Side;
                var landing = p.Landing;
                var hit = p.Hit;
                var passed = p.Passed;
                if (hit != null)
                    foreach (var target in passed ?? new List<EnemyActor> { hit })
                    {
                        if (target == null || target.Stats.IsDead)
                            continue;
                        var before = target.Stats.CurrentHealth;
                        if (StrikeEnemy(target, side, rate, isSkill: true))
                            return true;
                        if (Relics.Has(RelicType.ShadowStep) && !target.Stats.IsDead && before > target.Stats.CurrentHealth)
                            AddShadowEcho(target, (before - target.Stats.CurrentHealth) * Relics.ShadowStepEchoRate);
                        if (Traits.Has(TraitType.DashMark) && DashMark(target, side)) // 분신도 표식을 쌓는다(11-03 사용자)
                            return true;
                    }
                if (TyrantLanding(landing, hit, rate))
                    return true;
            }
            return false;
        }

        /// <summary>회전 베기 대상 수(주변 8칸의 살아있는 몹) - 봇 판단용.</summary>
        /// <summary>봇용 - 회전 베기 범위(주변 8칸)에 반격 자세인 반격병이 있는지(맞히면 되받아친다).</summary>
        public bool SpinHitsGuard()
        {
            foreach (var offset in SpinOffsets)
                if (Map.GetActorAt(GridPos + offset) is EnemyActor e && !e.Stats.IsDead && e.IsGuarding)
                    return true;
            return false;
        }

        public int CountSpinTargets()
        {
            var seen = new HashSet<EnemyActor>(); // 3x3 보스는 여러 칸이 걸쳐도 한 마리
            foreach (var offset in SpinOffsets)
                if (Map.GetActorAt(GridPos + offset) is EnemyActor e && !e.Stats.IsDead)
                    seen.Add(e);
            return seen.Count;
        }

        /// <summary>E 회전 베기 - 주변 8칸 몹 전체를 공격력의 80%로(치명타는 몹마다 따로). 주변에 몹이 없으면 false(턴 소모 없음).</summary>
        // ---- 무한 모드 스킬(EndlessSkills)이 쓰는 한 턴 행동 ----
        public void BeginSkillAction()
        {
            BeginAction();
            PlayAttackFlash();
        }

        public void EndSkillTurn() => EndTurn();

        /// <summary>스킬 피해 - 방패 무시, 흡혈 없음(회전 베기와 같은 스킬 취급). 방이 넘어갔으면 true.</summary>
        public bool SkillStrike(EnemyActor enemy, float damageRate)
        {
            var d = enemy.GridPos - GridPos;
            var dir = new Vector2Int(System.Math.Sign(d.x), System.Math.Sign(d.y));
            if (dir == Vector2Int.zero)
                dir = Vector2Int.up;
            return StrikeEnemy(enemy, dir, damageRate, ignoreShield: true, isSkill: true);
        }

        private bool TrySpin()
        {
            if (SpinCooldown > 0)
                return false;

            var targets = SpinTargets();
            if (targets.Count == 0)
                return false;

            BeginAction();
            PlayLog.Act("회전베기");
            if (Relics.Has(RelicType.CrossCrest)) Relics.Mark(RelicType.CrossCrest);
            if (Relics.Has(RelicType.SpinningBlade)) Relics.Mark(RelicType.SpinningBlade);
            SpinCooldown = SpinCooldownTurns - EquipmentEffects.SkillCooldownReduction;
            LastSkill = AttackStyle.Spin;
            PlayAttackFlash();
            HitFeedback.OnSpin(this);
            SpinActive = true;
            if (SpinHoldMode) // 회전 2 "회전 중 행동" - 여러 턴 이어지는 회전(타격 전에 - 첫 바퀴 처치도 끝없는 회전으로 늘어나게)
            {
                _spinHoldTurns = Traits.SpinHoldTurns - 1; // 이번 회전이 첫 턴
                _spinCount = 1;
                _spinStormKills = 0;
                _spinJustUsed = true;
            }
            if (SpinStrikes(targets))
                return true; // 방 전환 - 남은 대상은 이미 정리됐다
            if (Traits.Has(TraitType.SpinHold) && !SpinHoldMode) // 회전 1 "삼연 회전" - 한 턴에 Traits.SpinTripleCount번(매번 기본 피해)
            {
                var wait = _whirlwindWait;
                for (var i = 1; i < Traits.SpinTripleCount; i++)
                {
                    var more = SpinTargets();
                    if (more.Count == 0)
                        break;
                    HitFeedback.OnSpin(this);
                    if (SpinStrikes(more))
                        return true;
                    wait = Mathf.Max(wait, _whirlwindWait);
                }
                _whirlwindWait = wait;
            }
            if (PulseWave())
                return true;

            if (_whirlwindWait > 0f && HitFeedback.Enabled)
                StartCoroutine(EndTurnAfter(_whirlwindWait)); // 유물 "돌풍 부채" - 밀려난 몹 그림이 다 보이고 나서 몹 턴
            else
                EndTurn();
            return true;
        }

        /// <summary>회전 베기가 닿는 몹(3x3 보스는 처음 걸린 칸 방향으로 한 번만).</summary>
        private List<(EnemyActor Enemy, Vector2Int Offset)> SpinTargets()
        {
            var targets = new List<(EnemyActor Enemy, Vector2Int Offset)>();
            foreach (var offset in SpinOffsets)
                if (Map.GetActorAt(GridPos + offset) is EnemyActor e && !e.Stats.IsDead && !targets.Any(t => t.Enemy == e))
                    targets.Add((e, offset));
            return targets;
        }

        /// <summary>회전 베기 한 바퀴의 타격 + 소용돌이·파동의 핵. 특성 "회전 유지"면 피해 Traits.SpinHoldDamageRate배(매 바퀴 같게). 방이 넘어갔으면 true.</summary>
        private bool SpinStrikes(List<(EnemyActor Enemy, Vector2Int Offset)> targets)
        {
            var rate = SpinDamageRate * (SpinHoldMode ? Traits.SpinHoldDamageRate : 1f); // 여러 턴 회전은 바퀴마다 깎고, 삼연 회전은 매번 기본 피해
            // 보스를 맨 뒤에 - 보스가 먼저 죽으면 남은 졸개가 같이 치워져서 그 뒤 타격이 의미 없어진다.
            foreach (var (enemy, offset) in targets.OrderBy(t => t.Enemy.IsBoss))
            {
                if (enemy == null || enemy.Stats.IsDead)
                    continue;
                if (StrikeEnemy(enemy, offset, rate, ignoreShield: true, isSkill: true, style: AttackStyle.Spin))
                    return true;
            }
            HitFeedback.OnSpinSnake(this, targets); // 12-01 고대 십자 "금빛 뱀" - 살아남은 몹을 한 마리씩 삼킴(그림만, 이번 회전이 뱀을 불렀을 때만)
            _whirlwindWait = 0f;
            if (Relics.Has(RelicType.Whirlwind) && WhirlwindPush(targets))
                return true;
            return false;
        }

        /// <summary>유물 "파동의 핵"(11-02 사용자 - 기절에서 바꿈: 삼연 회전·이어지는 회전으로 몹이 계속 기절했다) - 회전 베기가 끝날 때
        /// 주변 5x5로 파동, 그 안의 몹(같은 몹은 한 번)에게 공격력 × Relics.PulseCoreDamageRate. 방이 넘어갔으면 true.</summary>
        private bool PulseWave()
        {
            if (!Relics.Has(RelicType.PulseCore))
                return false;
            var struck = new HashSet<EnemyActor>();
            var hits = new List<(EnemyActor Enemy, Vector2Int Offset)>();
            for (var dx = -2; dx <= 2; dx++)
            for (var dy = -2; dy <= 2; dy++)
            {
                var offset = new Vector2Int(dx, dy);
                if (offset != Vector2Int.zero && Map.GetActorAt(GridPos + offset) is EnemyActor e && !e.Stats.IsDead && struck.Add(e))
                    hits.Add((e, offset));
            }
            RelicFx("relic_pulse", GridWorldPosition, 5f, 6f, sortingOrder: 2); // 전용 파동(예전엔 보스 고리 boss_ring에 푸른색만 입혔다)
            if (hits.Count == 0)
                return false;
            Relics.Mark(RelicType.PulseCore);
            foreach (var (enemy, offset) in hits)
            {
                if (enemy == null || enemy.Stats.IsDead)
                    continue;
                if (StrikeEnemy(enemy, offset, Relics.PulseCoreDamageRate, ignoreShield: true, isSkill: true))
                    return true;
            }
            return false;
        }

        // ---- 특성 "회전 유지"(11-02 사용자) - 회전 베기가 Traits.SpinHoldTurns턴 동안 이어진다(매 바퀴 피해 50%). 그동안은 제자리에서 돌기만 하고
        // (Update가 SpinHoldTickSeconds마다 저절로 한 턴), 특성 "회전 중 행동"이 있으면 걷기·공격·대시를 하면서 내 턴이 끝날 때마다 그 자리에서 한 바퀴. ----
        private const float SpinHoldTickSeconds = 0.35f;
        private int _spinHoldTurns;  // 남은 추가 바퀴
        private bool _spinJustUsed;  // 회전 베기를 쓴 그 턴 - EndTurn에서 한 바퀴 더 돌지 않게
        private float _spinHoldClock;

        /// <summary>회전이 이어지는 동안 다른 행동을 못 하는지(특성 "회전 중 행동"이 없을 때) - 11-02부터 여러 턴 회전은 회전 2를 찍어야만 생겨서 사실상 늘 false.</summary>
        public bool IsSpinLocked => _spinHoldTurns > 0 && !Traits.Has(TraitType.SpinFree);

        /// <summary>여러 턴 이어지는 회전인지 - 회전 2 "회전 중 행동"을 찍었을 때만(11-02 사용자: 회전 1은 한 턴 3연타, 2를 찍으면 예전처럼 이어지는 회전).</summary>
        private static bool SpinHoldMode => Traits.Has(TraitType.SpinHold) && Traits.Has(TraitType.SpinFree);

        // ---- 특성 "칼날 방패"(회전 4) - 이번 턴에 돌았으면(회전 베기·이어지는 바퀴) 그 몹 턴 동안 받는 피해 감소 + 화살·거미줄을 쳐낸다.
        // 특성 "끝없는 회전"(회전 5, 대표) - 도는 동안 몹을 Traits.SpinStormKillsPerTurn마리 처치할 때마다 회전 +1턴(11-02 사용자 - 예전엔 처치마다 +1, 7바퀴 뒤 5x5). ----
        private bool _spinActive;   // 이번 턴에 돌았다 - 다음 행동(BeginAction)에서 꺼진다
        private int _spinCount;     // 이번 회전에서 돈 바퀴 수(첫 바퀴 포함)
        private int _spinStormKills; // 끝없는 회전 - +1턴까지 모은 처치 수

        private bool SpinActive
        {
            set
            {
                _spinActive = value;
                Stats.GuardDamageFactor = value && Traits.Has(TraitType.SpinGuard) ? Traits.SpinGuardDamageFactor : 1f;
            }
        }

        /// <summary>몹의 화살·거미줄을 쳐내는지(EnemyActor가 쏘기 전에 본다).</summary>
        public bool DeflectsRanged => _spinActive && Traits.Has(TraitType.SpinGuard);


        /// <summary>쳐낸 화살·거미줄 표시(EnemyActor에서).</summary>
        public void OnDeflected()
        {
            DamagePopup.SpawnText(transform.position, Loc.T("쳐냄!"), new Color(0.75f, 0.9f, 1f));
            if (HitFeedback.Enabled)
                SfxPlayer.Play(Sfx.Block);
        }

        /// <summary>이어지는 회전 한 바퀴(EndTurn에서). 방이 넘어갔으면 true.</summary>
        private bool SpinHoldTick()
        {
            _spinHoldTurns--;
            _spinCount++;
            SpinActive = true;
            HitFeedback.OnSpin(this);
            var targets = SpinTargets();
            if (targets.Count > 0)
            {
                PlayAttackFlash();
                if (SpinStrikes(targets))
                    return true;
            }
            else
                HitFeedback.OnSpinSnake(this, targets); // 삼킬 몹이 없으면 뱀이 바로 파고든다
            return PulseWave();
        }

        /// <summary>유물 "돌풍 부채" - 회전 베기에 맞고 살아남은 몹을 나에게서 먼 쪽으로 2칸까지 민다(10-27 사용자 1 → 2). 가다가 벽·다른 몹·방 끝에 막히면 거기서 멈추고 공격력 30% 추가 피해.
        /// 큰 몹(보스)은 안 밀리고 추가 피해도 없다. 방이 넘어갔으면 true.</summary>
        private const float WhirlwindSlideSeconds = 0.2f; // 튕겨 날아가는 시간
        private const float KnockClipSeconds = 0.45f;     // 밀려남 그림 4장
        private const float CrashClipSeconds = 0.8f;      // 충돌 그림 6장
        private float _whirlwindWait;                     // 이번 회전 베기 뒤 몹 턴을 미룰 시간(그림이 다 보이게)

        private static System.Collections.IEnumerator PlayClipLater(SpriteAnimator anim, string clip, float seconds, float delay)
        {
            if (delay > 0f)
                yield return new WaitForSeconds(delay);
            if (anim != null)
                anim.PlayClip(clip, seconds, 0.1f);
        }

        /// <summary>몹 턴을 seconds초 뒤에 - 그동안 입력을 잠근다(밀려남·충돌 그림이 몹이 다시 걸어오기 전에 다 보이게).</summary>
        private System.Collections.IEnumerator EndTurnAfter(float seconds)
        {
            _room.IsInputLocked = true;
            yield return new WaitForSeconds(seconds);
            _room.IsInputLocked = false;
            EndTurn();
        }

        private bool WhirlwindPush(List<(EnemyActor Enemy, Vector2Int Offset)> targets)
        {
            int pushed = 0, crashed = 0;
            try
            {
                // 바깥쪽(십자 문장의 2칸 거리) 몹부터 - 안쪽 몹이 밀려날 자리를 먼저 비워 준다
                foreach (var (enemy, offset) in targets.OrderByDescending(t => Mathf.Abs(t.Offset.x) + Mathf.Abs(t.Offset.y)))
                {
                    if (enemy == null || enemy.Stats.IsDead || enemy.IsLarge || enemy.IsBoss || enemy.IsBladeProof)
                        continue; // 큰 몹·보스·기믹 몹(7층 분신·10층 거울상·4층 포탑)은 안 밀린다
                    var dir = new Vector2Int(System.Math.Sign(offset.x), System.Math.Sign(offset.y));
                    // 최대 WhirlwindPushCells칸 - 가다가 벽·다른 몹·방 끝·출구에 막히면 거기서 멈추고 부딪힌 피해(한 칸도 못 갔어도)
                    var to = enemy.GridPos;
                    var pushedFrom = enemy.GridPos;
                    var blocked = false;
                    for (var i = 0; i < Relics.WhirlwindPushCells; i++)
                    {
                        var next = to + dir;
                        if (!Map.IsWalkable(next) || next == _room.ExitPosition)
                        {
                            blocked = true;
                            break;
                        }
                        to = next;
                    }
                    if (to != enemy.GridPos)
                    {
                        var from = enemy.transform.position;
                        Map.MoveActor(enemy, to);
                        pushed++;
                        if (HitFeedback.Enabled)
                        {
                            // 걷기 모션(뒤돌아 한 걸음)이 아니라 튕겨 나가는 모습으로 - 그림 방향은 그대로, 낮게 미끄러지듯 날아가 착지
                            if (enemy.TryGetComponent<SpriteAnimator>(out var anim))
                                anim.SnapToGrid();
                            ActorJuice.Get(enemy).Hop(from, 0.15f, WhirlwindSlideSeconds, stretch: 0f, landSquish: 0.35f);
                            Fx.Play("crush_dust", enemy.GridWorldPosition, 0.9f, fps: 18f);
                            RelicFx("relic_gust", (from + enemy.GridWorldPosition) * 0.5f, 2f, 3f, Fx.Angle(dir)); // 밀려난 길 위로 바람 줄기
                        }
                    }
                    // 밀려남·부딪힘 그림(Sprites/{세트}/knock_south_·crash_south_ - 지금은 슬라임만, 없으면 튕겨 나가는 연출만)
                    if (HitFeedback.Enabled && enemy.TryGetComponent<SpriteAnimator>(out var reaction))
                    {
                        // 잘 보이게 길게(10-27 사용자 "너무 짧아 안 보인다") - 몹 턴은 그동안 기다린다(TrySpin → EndTurnAfter)
                        if (blocked)
                        {
                            var delay = to != enemy.GridPos || pushedFrom != enemy.GridPos ? WhirlwindSlideSeconds : 0f; // 날아가다 막혔으면 닿은 뒤에 철퍽
                            StartCoroutine(PlayClipLater(reaction, "crash", CrashClipSeconds, delay));
                            _whirlwindWait = Mathf.Max(_whirlwindWait, delay + CrashClipSeconds * 0.75f);
                        }
                        else
                        {
                            reaction.PlayClip("knock", KnockClipSeconds, 0.1f);
                            _whirlwindWait = Mathf.Max(_whirlwindWait, KnockClipSeconds);
                        }
                    }
                    if (!blocked)
                        continue;
                    crashed++;
                    if (StrikeEnemy(enemy, dir, Relics.WhirlwindWallRate, ignoreShield: true, isSkill: true))
                        return true;
                }
                return false;
            }
            finally
            {
                for (var i = 0; i < pushed + crashed; i++)
                    Relics.Mark(RelicType.Whirlwind);
                if (pushed + crashed > 0)
                    PlayLog.Note($"돌풍 부채: {pushed}마리 밀어냄, {crashed}마리 막혀서 추가 피해");
            }
        }

        /// <summary>행동 하나(이동/공격/대기/스킬)가 확정될 때 - 스킬 쿨타임과 거미줄 속박을 1 줄인다.</summary>
        private void BeginAction()
        {
            if (RootedTurns > 0)
                RootedTurns--;
            if (WebImmuneTurns > 0)
                WebImmuneTurns--;
            if (ReflectTurns > 0)
                ReflectTurns--;
            if (DashCooldown > 0)
                DashCooldown--;
            if (SpinCooldown > 0)
                SpinCooldown--;
            EndlessSkills.Tick(); // 무한 모드 스킬 쿨타임
            if (_dashReturnTurns > 0)
                _dashReturnTurns--;
            if (_spinActive)
                SpinActive = false; // 이번 행동에서 다시 돌면 다시 켜진다
            if (_dashChaining && !_inDash)
            {
                _dashChaining = false; // 대시 말고 다른 행동 - 연속 대시가 끊기고 쿨타임
                DashCooldown = DashCooldownMax;
            }
        }

        /// <summary>제자리 대기 - 아무것도 안 하고 한 턴 넘긴다(보스 저격 2발 같은 "움직이면 맞는" 공격 피하기용).</summary>
        private void Wait()
        {
            BeginAction();
            PlayLog.Act("대기");
            Tutorial.NotifyWaited(); // 첫 판 안내 "대기" 단계
            EndTurn();
        }

        /// <summary>자동 플레이 봇용 - 대기 키를 누른 것과 같다.</summary>
        public void BotWait()
        {
            if (CanAct)
                Wait();
        }

        /// <summary>자동 플레이 봇용 - Q+방향키와 같다. 못 쓰면 false.</summary>
        public bool BotDash(Vector2Int direction) => CanAct && TryDash(direction);

        /// <summary>자동 플레이 봇용 - E와 같다. 못 쓰면 false.</summary>
        public bool BotSpin() => CanAct && TrySpin();

        private void EndTurn()
        {
            if (_spinJustUsed)
                _spinJustUsed = false;
            else if (_spinHoldTurns > 0 && SpinHoldTick())
                return; // 방 전환
            if (ResolveShadowEchoes())
                return; // 유물 "그림자 망토" - 내 행동과 함께 그림자들이 벴고, 그걸로 방이 끝났다
            PlayLog.Turn();
            _room.RunEnemyTurns();
        }

        /// <summary>공격 모션 한 번(도트 그림이 없어 사각형이면 생략).</summary>
        /// <param name="direction">때린 쪽 - 회전 베기처럼 없으면 지금 보는 쪽</param>
        private void PlayAttackFlash(Vector2Int direction = default) => _anim?.PlayAttack(direction);
    }
}
