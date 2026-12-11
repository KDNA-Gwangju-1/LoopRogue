using UnityEngine;

namespace LoopRogue
{
    /// <summary>로비 허브의 NPC "시간지기 노인" - 장기 의뢰(LobbyQuests) 보상 받기 / 의뢰 현황 / 세계관 이야기(스테이지마다 바뀜) /
    /// 고리에 대해(누적 회차로 열리는 기억의 조각) / 조언. 인사는 누적 회차(LoopRecord)에 따라 바뀌고, 몇몇 회차엔 한 번만 하는 말이 있다.
    /// 로비 방(LobbyRoom)의 노인 NPC에게 부딪히거나 Space, 또는 4 키로 말을 건다(LobbyBootstrap).</summary>
    public static class LobbyGuide
    {
        public static string Name => Loc.T("시간지기 노인");

        private static readonly System.Random Rng = new System.Random();

        /// <summary>보스방에서 죽었을 때 사망 창에 먼저 띄우는 조언.</summary>
        private static readonly LocCache<string[]> BossTipsCache = new LocCache<string[]>(() => new string[]
        {
            Loc.T("보스방엔 안개가 없네. 바닥의 빨간 칸은 다음 턴에 맞는 자리니 비켜서게. 움직일 데가 없으면 Space로 버티는 것도 방법이야."),
            Loc.T("<color=#FFD966>섬광탄</color>은 보스의 예고 공격을 취소하고 잠깐 기절시키지. 아껴 두다 죽으면 그게 제일 아까운 걸세."),
            Loc.T("<color=#FFD966>반사 부적</color>을 켜 두면 보스의 공격 한 번을 막고 그대로 되돌려 주지."),
            Loc.T("보스가 부른 졸개는 보스를 쓰러뜨리면 같이 사라지네. 졸개만 쫓다 지치지 말게."),
            Loc.T("보스한테 계속 막힌다면 뽑기와 영약으로 몸부터 키우게. 버틸 체력이 있어야 패턴도 보이는 법이지."),
        });
        private static string[] BossTips => BossTipsCache.Value; // 언어가 바뀌면 다시 만든다(LocCache)

        private static readonly LocCache<string[]> TipsCache = new LocCache<string[]>(() => new string[]

        {
            Loc.T("방을 다 비우면 <color=#7FD4FF>파란 출구 칸</color>이 열리네. 안개 속에 숨어 있으니 직접 찾아야 해."),
            Loc.T("층마다 보물상자가 하나는 꼭 숨어 있네. 출구로 나가기 전에 방을 한 바퀴 둘러보게."),
            Loc.T("방을 비우면 최대 체력의 10%가 돌아오네. 많이 깎였다면 다음 방은 조심스럽게 들어가게."),
            Loc.T("층에 들어갈 때나 죽은 뒤엔 시작할 방을 고를 수 있네. B를 누르면 보스방으로 바로 갈 수도 있지. 자신 있다면 말이야."),
            Loc.T("같은 층을 오래 돌수록 일반 몹 보상이 조금씩 줄어드네(절반까지). 버틸 만하면 앞으로 나아가게."),
            Loc.T("불붙은 폭발병 주변의 주황 칸은 다음 턴에 터지네. 터지기 전에 잡으면 불발이야."),
            Loc.T("거미줄에 묶이면 이동과 대시가 막히지만 공격과 회전 베기는 되네. <color=#FFD966>정화제</color>로 바로 풀 수도 있고."),
            Loc.T("궁수는 같은 줄에서만 쏜다네. 대각선으로 돌아서 다가가게. 벽 뒤에선 못 쏘지."),
            Loc.T("층 보스를 처음 쓰러뜨리면 유물을 하나 고를 수 있네. 유물은 영구라 신중하게 고르게."),
            Loc.T("뽑기는 10연차가 9번 값이라 한 번이 공짜일세."),
            Loc.T("영약은 살수록 5골드씩 비싸지네. 떠돌이 상인은 첫 구매 값에 파니, 만나면 꼭 들여다보게."),
            Loc.T("아이템은 종류마다 하나씩만 들 수 있네. 아끼다 죽으면 다 잃으니 쓰는 게 이득이야."),
            Loc.T("<color=#FFD966>횃불</color>을 놓아두면 그 주변이 계속 밝게 보이네. 넓은 방에서 출구를 찾을 때 좋지."),
            Loc.T("방을 비우면 가끔 <color=#FFD966>떠돌이 상인</color>이 나타나네. 영약이나 뽑기권, 슬롯 이용권을 싸게 파는 날도 있지."),
            Loc.T("보랏빛 연기와 함께 <color=#C890FF>그림자 거래상</color>이 나타나거든 조심하게. 힘을 주지만 반드시 값을 받아 가지. 죽으면 거래도 풀리긴 하네만."),
            Loc.T("층마다 첫 방을 비우면 <color=#FFD966>길 잃은 모험가</color>가 나올 때가 있네. 방 10까지 가면 거기서 기다렸다가 보상을 준다더군."),
            Loc.T("Space로 제자리에서 기다릴 수 있네. 보스가 예고한 칸에서 비켜서 한 박자 쉬는 것도 실력이지."),
            Loc.T("아이템은 퀵슬롯(1/2/3)에 올린 것만 쓸 수 있어. I로 가방을 열어 미리 등록해 두게."),
            Loc.T("Q 대시는 달려들면서 한 대, E 회전 베기는 둘러싸였을 때. 쿨타임을 늘 보고 있게."),
            Loc.T("방패병은 정면으로 때리면 거의 안 들어가. 옆으로 돌아가거나 회전 베기로 방패를 무시하게."),
            Loc.T("장비 뽑기는 많이 뽑을수록 상점 레벨이 올라서 좋은 등급이 잘 나온다네."),
            Loc.T("죽거나 도중에 나오면 그 시도에서 번 골드 일부를 잃어. 벌 만큼 벌었다 싶으면 보스 전에 정리하는 것도 방법이지."),
            Loc.T("조언? 덜 죽게. ...농담일세. 진짜 조언은 이거야: 체력이 반 아래면 욕심내지 말게."),
            Loc.T("오래된 던전엔 숨겨진 게 많지. 금이 간 벽을 보거든 폭탄 냄새를 맡게 해 주게. 허허."),
            Loc.T("내 조언을 다 귀담아들었다면 자네는 지금쯤 10층에 있어야 하지 않나? 허허."),
        });

        private static string[] Tips => TipsCache.Value; // 언어가 바뀌면 다시 만든다(LocCache)

        // ---- 루프 회차별 대사(LoopRecord) ----

        /// <summary>특정 누적 사망 수에 처음 말을 걸 때 한 번만 하는 말 - LoopRecord.Milestones와 같은 순서.</summary>
        private static readonly LocCache<string[]> MilestoneLinesCache = new LocCache<string[]>(() => new string[]
        {
            Loc.T("...처음으로 죽었군. 아팠나? 걱정 말게, 되찾은 기억은 그대로 남아 있을 걸세. 죽어서 돌아온 사람한테서는 문이 다시 안 가져가."),
            Loc.T("열 번. 이쯤 되면 다들 묻지. '왜 끝나지 않느냐'고. 답은... 아직 이르네."),
            Loc.T("서른 번째군. 혹시 꿈에서 같은 방을 본 적 있나? 고리가 자네 안으로 스며들고 있다는 뜻일세."),
            Loc.T("쉰 번. 벽화 속 기사는 딱 이쯤에서 세는 걸 그만뒀다더군. 자네는 그러지 말게. 세는 동안은 아직 자네 자신이니까."),
            Loc.T("백 번째 귀환이군. ...이건 비밀인데, 나는 저 문 안에 한 번도 들어가 본 적이 없네. 누군가는 바깥에 남아야 했거든."),
            Loc.T("이백. 자네는 이미 나보다 멀리 왔어. 이 고리를 끊는 자가 있다면, 그건 분명 자네일세."),
        });
        private static string[] MilestoneLines => MilestoneLinesCache.Value; // 언어가 바뀌면 다시 만든다(LocCache)

        /// <summary>회차 구간(LoopRecord.Tier)별 인사 - {0} = 누적 사망 수. 구간마다 몇 개 중 하나.</summary>
        private static readonly LocCache<string[][]> TierGreetingsCache = new LocCache<string[][]>(() => new string[][]
        {
            new[] { Loc.T("...깼구먼. 자네한텐 처음 보는 얼굴이겠지. 여긴 죽어도 끝나지 않는 곳이니, 너무 겁먹지는 말게.") },
            new[]
            {
                Loc.T("또 돌아왔군. 처음엔 다들 그렇게 쓰러진다네. 부끄러워할 것 없어."),
                Loc.T("돌아왔나. 죽음이 끝이 아니라는 게 아직 낯설지?"),
                Loc.T("벌써 왔나? 차 한 잔 우릴 시간도 안 됐는데."),
                Loc.T("허허, 그 표정. 처음 죽은 녀석들은 다 그 얼굴이지."),
            },
            new[]
            {
                Loc.T("자네 얼굴이 이제 낯설지 않군. {0}번째 귀환이던가?"),
                Loc.T("또 왔군. 문 여는 소리만 들어도 자네인 줄 알겠어."),
                Loc.T("{0}번째라... 문지기 녀석들이 자네를 '단골'이라고 부른다더군."),
                Loc.T("또 졌나? 아니, 말 안 해도 돼. 얼굴에 다 쓰여 있어."),
            },
            new[]
            {
                Loc.T("{0}번... 그 정도면 고리가 자네를 기억하기 시작했을 걸세."),
                Loc.T("돌아올 때마다 눈빛이 조금씩 달라지는군. 좋은 쪽인지는 모르겠지만."),
                Loc.T("{0}번. 이쯤이면 죽는 데에도 요령이 붙었겠군. 사는 요령은 아직인가?"),
                Loc.T("자네가 죽을 때마다 내 찻잔에 금이 하나씩 간다네. 슬슬 새 잔을 사야겠어."),
            },
            new[]
            {
                Loc.T("자네가 문을 열고 들어올 때마다 바람 냄새가 조금씩 달라져. {0}번이나 돌았으니 그럴 만도 하지."),
                Loc.T("{0}번. 이젠 자네가 고리를 도는 건지, 고리가 자네를 도는 건지 모르겠군."),
                Loc.T("{0}번이나 죽었으면 몬스터들한테 밥이라도 얻어먹어야 하는 거 아닌가?"),
                Loc.T("내가 젊었을 땐 말이야... 아니, 됐네. 그땐 이 의자에 앉은 지 얼마 안 됐을 때라 문만 쳐다보고 있었지."),
            },
            new[]
            {
                Loc.T("{0}번. 이젠 내가 자네를 기다리고 있었다는 걸 숨기지 않겠네."),
                Loc.T("어서 오게. ...자네가 쓰러져서가 아니라 제 발로 저 문을 걸어 나오는 날, 그게 고리가 끊긴 날이겠지."),
                Loc.T("{0}번이라... 고리가 자네를 놓아주지 않는 게 아니라, 자네가 고리를 못 놓는 것 같군."),
                Loc.T("또 왔나. 이번엔 무슨 핑계인가? 함정? 운? 아니면 그냥 실력?"),
            },
        });
        private static string[][] TierGreetings => TierGreetingsCache.Value; // 언어가 바뀌면 다시 만든다(LocCache)

        /// <summary>상황 도발 - 인사 뒤에 가끔 한 줄 덧붙인다(TauntChance). 조건이 맞는 것 중 하나.</summary>
        private const double TauntChance = 0.5;
        private const int StuckAttempts = 5; // 한 층에서 이만큼 시도했으면 "막혔다"로 본다

        private static string SituationalTaunt()
        {
            var options = new System.Collections.Generic.List<string>();
            var stage = StageProgress.CurrentStage;
            var attempts = StageProgress.AttemptsThisStage;
            if (attempts >= StuckAttempts)
            {
                options.Add(Loc.F("{0}층에서만 벌써 {1}번째군. 그 층 몬스터들이 자네 이름을 외웠겠어.", stage, attempts));
                options.Add(Loc.F("{0}층 문지기가 자네 안부를 묻더군. 언제 또 오냐고.", stage));
            }
            if (GoldWallet.Gold < GachaSystem.TicketPrice)
            {
                options.Add(Loc.T("주머니가 가볍군. 죽을 때마다 흘리고 다니니 그렇지."));
                options.Add(Loc.T("골드가 그것뿐인가? 도박장 근처엔 얼씬도 하지 말게."));
            }
            if (SlotMachine.Tickets > 0)
                options.Add(Loc.F("슬롯 이용권을 {0}장이나 쥐고 있군. 아껴 두면 이자라도 붙는 줄 아나?", SlotMachine.Tickets));
            return options.Count > 0 && Rng.NextDouble() < TauntChance ? options[Rng.Next(options.Count)] : null;
        }

        /// <summary>"고리에 대해" - 누적 사망 수가 쌓일수록 하나씩 열리는 기억의 조각.</summary>
        private static readonly LocCache<(int Deaths, string Text)[]> FragmentsCache = new LocCache<(int Deaths, string Text)[]>(() => new (int Deaths, string Text)[]
        {
            (5, Loc.T("이 고리는 누군가의 '후회'로 만들어졌다고 하네. 같은 순간을 몇 번이고 다시 살고 싶었던 누군가의.")),
            (15, Loc.T("던전의 몬스터들도 고리에 갇혀 있네. 그래서 같은 자리에서, 같은 모습으로 자네를 기다리는 거지. 녀석들도 지쳤을 걸세.")),
            (30, Loc.T("떠돌이 상인? 그 친구는 고리 사이를 오가는 몇 안 되는 존재야. 어떻게 그러는지는 나도 몰라. 묻지 않는 게 예의지.")),
            (60, Loc.T("길 잃은 모험가는... 자네가 처음 들어오기 전에도 1층에 있었네. 늘 같은 붕대, 같은 지팡이로. 그 녀석은 자기가 몇 번째인지 기억 못 해.")),
            (100, Loc.T("고리를 만든 자는 10층 아래에 있다고들 하지. 하지만 내 생각엔... 고리를 만든 건 들어온 사람들 자신일지도 모르네. 돌아오고 싶은 마음이 문을 연 거야.")),
        });
        private static (int Deaths, string Text)[] Fragments => FragmentsCache.Value; // 언어가 바뀌면 다시 만든다(LocCache)

        public static void Talk()
        {
            var milestone = LoopRecord.PendingMilestone;
            if (milestone.HasValue && NpcDialogUI.Instance != null && !Demo.On) // 체험판은 스토리 대사 없음
            {
                LoopRecord.MarkMilestoneSeen(milestone.Value);
                var milestoneIndex = System.Array.IndexOf(LoopRecord.Milestones, milestone.Value);
                if (milestoneIndex == 0 && StoryPlayer.Play("M1", null, () => ShowRoot(null)))
                    return; // 12-09 스토리 - 첫 사망 뒤 첫 대화는 막간 장면 「또 왔구먼」
                var line = MilestoneLines[milestoneIndex];
                NpcDialogUI.Instance.Show(Name, line, new[] { new NpcDialogUI.Choice("...", () => ShowRoot(null)) });
                return;
            }
            ShowRoot(null);
        }

        /// <summary>노인에게 아직 못 들은 특별한 말이 있는지(로비 버튼 표시용).</summary>
        public static bool HasSomethingToSay => !Demo.On && LoopRecord.PendingMilestone.HasValue;

        private static NpcDialogUI.Choice Back => new NpcDialogUI.Choice(Loc.T("돌아간다"), () => ShowRoot(Loc.T("또 궁금한 게 있나?")));
        private static NpcDialogUI.Choice Leave => new NpcDialogUI.Choice(Loc.T("떠난다"), null);

        private static void ShowRoot(string line)
        {
            var ui = NpcDialogUI.Instance;
            if (ui == null)
                return;

            var pending = LobbyQuests.PendingCount;
            var body = line ?? Greeting();
            if (pending > 0)
                body += Loc.F("\n<color=#FFD966>약속한 보상이 {0}건 쌓여 있네.</color>", pending);

            var unlocked = UnlockedFragments;
            var choices = new System.Collections.Generic.List<NpcDialogUI.Choice>
            {
                new NpcDialogUI.Choice(pending > 0 ? Loc.F("의뢰 보상 받기 <color=#FFD966>({0}건)</color>", pending) : Loc.T("의뢰 보상 받기 <color=#888888>(받을 보상 없음)</color>"),
                    Claim, enabled: pending > 0),
                new NpcDialogUI.Choice(Loc.T("의뢰 현황"), ShowQuests),
                new NpcDialogUI.Choice(Loc.T("이 던전에 대해"), ShowLore),
                new NpcDialogUI.Choice(unlocked > 0 ? Loc.F("고리에 대해 묻는다 <color=#B9A0FF>(기억의 조각 {0}/{1})</color>", unlocked, Fragments.Length)
                        : Loc.T("고리에 대해 묻는다 <color=#888888>(아직 들려줄 게 없다)</color>"),
                    () => ShowFragment(unlocked - 1), enabled: unlocked > 0),
                new NpcDialogUI.Choice(Loc.T("조언을 구한다"), ShowTip),
                Leave,
            };
            if (Demo.On)
                choices.RemoveRange(2, 2); // 체험판 - 세계관 이야기·기억의 조각(스토리) 빼기
            ui.Show(Name, body, choices);
        }

        private static string Greeting()
        {
            if (Demo.On) // 체험판 - 고리·귀환 이야기 없이 인사 + 지금 상태 조언 한 줄
            {
                var demoTip = SituationalTip();
                var hello = Loc.T("왔나, 모험가. 던전에 들어가기 전에 준비는 단단히 하게.");
                return demoTip == null ? hello : $"{hello}\n<color=#9FD8FF>{demoTip}</color>";
            }
            var deaths = LoopRecord.TotalDeaths;
            var lines = TierGreetings[LoopRecord.Tier];
            var greeting = string.Format(lines[Rng.Next(lines.Length)], deaths);
            if (deaths == 0)
                return greeting;

            // 도발 아니면 지금 상태에 맞는 조언 한 줄(둘 다 붙이면 말이 너무 길어진다).
            var taunt = SituationalTaunt();
            var tip = taunt == null ? SituationalTip() : null;
            if (taunt != null)
                greeting += $"\n<color=#FFB080>{taunt}</color>";
            else if (tip != null)
                greeting += $"\n<color=#9FD8FF>{tip}</color>";

            var stage = StageProgress.CurrentStage;
            var stageLine = stage >= StageProgress.MaxStage
                ? Loc.T("여기까지 왔나. 고리의 끝이 가깝네.")
                : Loc.F("지금은 {0}층이던가?", stage);
            return Loc.F("{0}\n<size=13><color=#9AA0AA>{1}  (지금까지의 귀환: {2}번)</color></size>", greeting, stageLine, deaths);
        }

        private static int UnlockedFragments
        {
            get
            {
                var count = 0;
                foreach (var f in Fragments)
                    if (LoopRecord.LifetimeDeaths >= f.Deaths) // 이야기 조각은 회차를 넘어 남는다
                        count++;
                return count;
            }
        }

        /// <summary>기억의 조각 하나 - 열린 조각끼리 앞뒤로 넘겨 본다. 다 안 열렸으면 다음 조각까지 남은 회차를 귀띔.</summary>
        private static void ShowFragment(int index)
        {
            var unlocked = UnlockedFragments;
            index = Mathf.Clamp(index, 0, unlocked - 1);
            var text = Loc.F("<color=#B9A0FF>기억의 조각 {0}</color>\n{1}", index + 1, Fragments[index].Text);
            if (index == unlocked - 1 && unlocked < Fragments.Length)
                text += Loc.F("\n<size=13><color=#9AA0AA>...나머지는 자네가 {0}번 더 돌아오면 이야기하지.</color></size>", Fragments[unlocked].Deaths - LoopRecord.LifetimeDeaths);

            NpcDialogUI.Instance.Show(Name, text, new[]
            {
                new NpcDialogUI.Choice(Loc.T("이전 조각"), () => ShowFragment(index - 1), enabled: index > 0),
                new NpcDialogUI.Choice(Loc.T("다음 조각"), () => ShowFragment(index + 1), enabled: index < unlocked - 1),
                Back,
                Leave,
            });
        }

        private static void Claim()
        {
            var gold = LobbyQuests.ClaimAll();
            NpcDialogUI.Instance.Show(Name, Loc.F("약속은 약속이지. 받게.\n<color=#FFD966>골드 +{0}</color>", gold), new[] { Back, Leave });
        }

        private static void ShowQuests()
        {
            var stage = StageProgress.CurrentStage;
            var stageLine = stage >= StageProgress.MaxStage
                ? Loc.T("<b>층 돌파 의뢰</b> - 마지막 층까지 왔네. 더 줄 건 없어.")
                : Loc.F("<b>층 돌파 의뢰</b> - {0}층 보스를 쓰러뜨리고 {1}층에 닿으면 보상", stage, stage + 1);
            var killLine = Loc.F("<b>토벌 의뢰</b> - 누적 처치 {0}마리, ", LobbyQuests.LifetimeKills) +
                           Loc.F("다음 보상까지 {0}마리 ({1}마리마다 보상)", LobbyQuests.KillsToNextMilestone, LobbyQuests.KillMilestone);
            var wandererLine = RunQuest.Active
                ? Loc.F("\n<b>모험가의 부탁</b> - {0} <color=#FFD966>(진행 중, 지금 {1}층)</color>", RunQuest.Goal, stage)
                : string.Empty;
            NpcDialogUI.Instance.Show(Name,
                Loc.F("{0}\n{1}{2}\n<size=13><color=#9AA0AA>내 보상은 나한테 와서 받아 가게. 죽어도 사라지지 않네.</color></size>", stageLine, killLine, wandererLine),
                new[] { Back, Leave });
        }

        private static void ShowLore()
        {
            var stage = StageProgress.CurrentStage;
            var text = stage <= 3
                ? Loc.T("이 던전은 죽어도 끝나지 않아. 쓰러지면 같은 층 입구로 돌아가지... 대신 네가 쌓은 힘은 그대로 남네. 그게 이 고리의 유일한 자비야.")
                : stage <= 6
                    ? Loc.T("층마다 문지기가 있네. 그 녀석을 쓰러뜨려야만 고리가 한 칸 앞으로 나아가지. 그 전엔 몇 번을 죽든 같은 층이야.")
                    : stage < StageProgress.MaxStage
                        ? Loc.T("깊이 내려갈수록 고리를 만든 자의 숨결이 느껴질 걸세. 나는 내려가 보지 않았지만... 문 너머로 늘 그 숨소리가 들렸지.")
                        : Loc.T("마지막 층이군. 그 끝에서 무엇을 보든, 이 고리를 끊을 수 있는 건 자네뿐이야.");
            NpcDialogUI.Instance.Show(Name, text, new[] { Back, Leave });
        }

        // ---- 조언(팁) ----

        private static int _lastTip = -1;

        /// <summary>일반 조언 하나 - 바로 앞에 한 것과 겹치지 않게.</summary>
        private static string RandomGeneralTip()
        {
            var i = Rng.Next(Tips.Length);
            if (i == _lastTip)
                i = (i + 1) % Tips.Length;
            _lastTip = i;
            return Tips[i];
        }

        /// <summary>사망 창에 띄우는 노인의 한마디(GameHUD) - 보스방에서 죽었으면 보스 조언을 먼저.</summary>
        public static string DeathTip(bool bossRoom) =>
            bossRoom && Rng.NextDouble() < 0.7 ? BossTips[Rng.Next(BossTips.Length)] : RandomGeneralTip();

        /// <summary>지금 상태를 보고 하는 조언(빈 장비 칸, 안 쓴 뽑기권, 해금된 영약 등) - 해당하는 게 없으면 null.</summary>
        private static string SituationalTip()
        {
            var options = new System.Collections.Generic.List<string>();
            foreach (ItemSlot slot in System.Enum.GetValues(typeof(ItemSlot)))
                if (!EquipmentWallet.GetEquipped(slot).HasValue)
                    options.Add(Loc.F("아직 <color=#FFD966>{0}</color>이(가) 없군. 맨몸으로 내려가지 말고 뽑기 상점부터 들르게.", EquipmentData.Templates[slot].BaseName));
            if (GachaSystem.Tickets > 0)
                options.Add(Loc.F("뽑기권이 {0}장 있군. 뽑기 상점에서 1회 뽑기를 누르면 골드 대신 뽑기권이 먼저 쓰이네.", GachaSystem.Tickets));
            if (StatPotionWallet.IsUnlocked(PotionType.Critical) && StatPotionWallet.GetCount(PotionType.Critical) == 0)
                options.Add(Loc.T("이제 <color=#FFD966>치명타 영약</color>을 살 수 있네. 한 방이 세지면 보스전이 훨씬 짧아지지."));
            if (StageProgress.AttemptsThisStage >= StuckAttempts)
                options.Add(Loc.F("{0}층에서 막혔다면 영약과 장비를 먼저 올리게. 몸이 버텨야 실력도 나오는 법이지.", StageProgress.CurrentStage));
            foreach (ItemSlot slot in System.Enum.GetValues(typeof(ItemSlot)))
            {
                if (GoldWallet.Gold >= GachaSystem.GetMultiPullCost(slot))
                {
                    options.Add(Loc.F("골드가 {0}이나 있군. 뽑기는 10연차가 1회분 공짜니 한 번에 돌리게.", GoldWallet.Gold));
                    break;
                }
            }
            return options.Count > 0 ? options[Rng.Next(options.Count)] : null;
        }

        /// <summary>첫 조언은 지금 상태에 맞는 것부터, "다른 조언도"는 일반 조언.</summary>
        private static void ShowTip() => ShowTipText(SituationalTip() ?? RandomGeneralTip());

        private static void ShowTipText(string tip) =>
            NpcDialogUI.Instance.Show(Name, tip,
                new[] { new NpcDialogUI.Choice(Loc.T("다른 조언도"), () => ShowTipText(RandomGeneralTip())), Back, Leave });
    }
}
