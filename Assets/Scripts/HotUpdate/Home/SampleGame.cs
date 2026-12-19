using System;
using System.Collections.Generic;
using UnityEngine;

namespace HotUpdate.Home
{
    /// <summary>
    /// 最小可玩示例（可删）：点一下加分、自动存档、切关卡。
    ///
    /// 这份代码演示的是框架能力怎么拼起来，而不是玩法本身：
    /// - <see cref="EventBus"/>：UI 与逻辑解耦（分数变化 / 关卡切换各发一个事件）
    /// - <see cref="SaveSystem"/>：进度落盘（persistentDataPath/save/sample_game.json）
    /// - <see cref="GameFlow"/>：切关卡（自动带加载遮罩）
    /// - <see cref="Tween"/>：按钮点击的缩放反馈
    ///
    /// 换成自己的玩法后，把本文件连同 <see cref="LevelView"/>、<see cref="LevelMarker"/>、
    /// 示例关卡场景一起删掉即可，框架不依赖它们。
    /// </summary>
    public static class SampleGame
    {
        /// <summary>存档 key（文件为 save/sample_game.json）。</summary>
        private const string SaveKey = "sample_game";

        /// <summary>首个关卡场景的 Addressable 地址。</summary>
        public const string FirstLevelAddress = "games/main/Levels/Level1";

        /// <summary>第二个关卡场景的 Addressable 地址。</summary>
        public const string SecondLevelAddress = "games/main/Levels/Level2";

        private static SampleState _state;

        /// <summary>当前存档数据（首次访问时从磁盘读取，读不到就是默认值）。</summary>
        public static SampleState State
        {
            get
            {
                if (_state == null)
                {
                    _state = SaveSystem.Load<SampleState>(SaveKey) ?? new SampleState();
                }

                return _state;
            }
        }

        /// <summary>清空内存态（测试用：让下一次访问 State 重新从磁盘读）。</summary>
        public static void ResetForTests()
        {
            _state = null;
        }

        /// <summary>
        /// 切换存档槽（多档存档）：换到别的槽后内存态作废，下一次访问 State 会读新槽的档。
        /// 槽位按 0..MaxSlot **循环**（99 的下一槽回到 0）。
        /// 只切「当前槽」，不主动重新进场景；要立刻按新档刷新界面再调 <see cref="Enter"/>。
        /// </summary>
        public static void SwitchSlot(int slot)
        {
            // 取模循环：+1 走到 99 后回 0，负数回卷到 99（以前直接钳制，到 99 就卡住不再动）
            var count = SaveSystem.MaxSlot + 1;
            var wrapped = ((slot % count) + count) % count;
            SaveSystem.SwitchSlot(wrapped);
            _state = null;

            // 换槽 = 换一整套存档：广播一次新槽的分数，让已经挂着的 UI 立刻显示新档的数
            // （没有订阅方时 Publish 是空操作，不会出错）
            EventBus.Publish(new SampleEvents.ScoreChanged(State.score));
        }

        /// <summary>当前存档槽（0 起）。</summary>
        public static int ActiveSlot => SaveSystem.ActiveSlot;

        /// <summary>进入示例玩法：读档、挂 UI、进第一关。</summary>
        public static void Enter()
        {
            Debug.Log($"[SampleGame] 进入示例玩法（分数 {State.score}，关卡 {State.levelIndex + 1}）");
            LevelView.Ensure(State.levelIndex);

            var address = LevelAddressFor(State.levelIndex);
            if (!string.IsNullOrEmpty(address))
            {
                GameFlow.LoadLevel(address, LevelDisplayName(State.levelIndex));
            }
        }

        /// <summary>点一下：加 1 分并立即存档（分数变化由 <see cref="SampleEvents.ScoreChanged"/> 通知 UI）。</summary>
        public static void AddScore()
        {
            State.score++;
            Save();
            EventBus.Publish(new SampleEvents.ScoreChanged(State.score));
        }

        /// <summary>切换到下一关（1 → 2 → 1 循环），切完存档。</summary>
        public static void NextLevel()
        {
            State.levelIndex = (State.levelIndex + 1) % 2;
            Save();
            GameFlow.LoadLevel(LevelAddressFor(State.levelIndex), LevelDisplayName(State.levelIndex));
        }

        /// <summary>清空存档（示例里的「重置」按钮）。</summary>
        public static void ResetProgress()
        {
            State.score = 0;
            State.levelIndex = 0;
            Save();
            EventBus.Publish(new SampleEvents.ScoreChanged(State.score));
            GameFlow.LoadLevel(FirstLevelAddress, LevelDisplayName(0));
        }

        private static string LevelAddressFor(int levelIndex)
        {
            return levelIndex == 0 ? FirstLevelAddress : SecondLevelAddress;
        }

        /// <summary>加载遮罩上给玩家看的关卡名（别把 Addressable 地址亮给玩家）。</summary>
        private static string LevelDisplayName(int levelIndex)
        {
            var pattern = Common.Localization.Localization.Get("ui.sample.level");
            if (pattern == "ui.sample.level")
            {
                pattern = "第 {0} 关";
            }

            return string.Format(pattern, levelIndex + 1);
        }

        private static void Save()
        {
            SaveSystem.Save(SaveKey, State);
        }
    }

    /// <summary>示例存档结构：必须是 [Serializable] + public 字段，JsonUtility 才能序列化。</summary>
    [Serializable]
    public class SampleState
    {
        public int score;
        public int levelIndex;
    }

    /// <summary>示例用事件定义（放在这里是为了示例自包含；正式项目建议集中到 GameEvents.cs）。</summary>
    public static class SampleEvents
    {
        /// <summary>分数变化（UI 收到后刷新文本）。</summary>
        public readonly struct ScoreChanged
        {
            public int score { get; }

            public ScoreChanged(int score)
            {
                this.score = score;
            }
        }
    }
}
