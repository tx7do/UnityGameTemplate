using Main;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace EditorTests
{
    /// <summary>
    /// 屏幕日志（ConsoleToScreen）：挂上后收集日志、超长行按 120 列折行、最多保留 50 行。
    /// 这些是私有状态，用反射读 _logStr 验证，避免为测试加公开接口。
    ///
    /// 注意：用 Debug.Log 触发，断言时必须用 LogAssert.Expect 放行，否则用例会被日志判失败。
    /// </summary>
    public class ConsoleToScreenTests
    {
        private GameObject _go;
        private ConsoleToScreen _console;

        [SetUp]
        public void SetUp()
        {
            _go = new GameObject("[ConsoleToScreenTest]");
            _console = _go.AddComponent<ConsoleToScreen>();
            // 编辑模式下 AddComponent 不会触发 OnEnable（OnEnable 由播放模式激活流程驱动），
            // 这里手动触发一次，模拟真机上场景加载后的生命周期
            var onEnable = typeof(ConsoleToScreen).GetMethod("OnEnable",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            onEnable.Invoke(_console, null);
        }

        [TearDown]
        public void TearDown()
        {
            if (_go != null)
            {
                var onDisable = typeof(ConsoleToScreen).GetMethod("OnDisable",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                onDisable.Invoke(_console, null);
                Object.DestroyImmediate(_go);
            }
        }

        private string CurrentLog()
        {
            var field = typeof(ConsoleToScreen).GetField("_logStr",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.NotNull(field, "ConsoleToScreen 应有 _logStr 字段");
            return (string)field.GetValue(_console);
        }

        [Test]
        public void Log_AppendsLine()
        {
            LogAssert.Expect(LogType.Log, "第一条日志");
            Debug.Log("第一条日志");

            StringAssert.Contains("第一条日志", CurrentLog());
        }

        [Test]
        public void LongLine_IsWrappedAt120Columns()
        {
            var longLine = new string('x', 130);
            LogAssert.Expect(LogType.Log, longLine);
            Debug.Log(longLine);

            var log = CurrentLog();
            Assert.AreEqual(2, log.Split('\n').Length, "130 字符应折成两行");
            Assert.IsTrue(log.Split('\n')[0].Length <= 120);
        }

        [Test]
        public void MoreThan50Lines_KeepsLast50()
        {
            for (var i = 0; i < 60; i++)
            {
                LogAssert.Expect(LogType.Log, $"line-{i}");
                Debug.Log($"line-{i}");
            }

            var lines = CurrentLog().Split('\n');
            Assert.AreEqual(50, lines.Length, "最多保留 50 行");
            Assert.AreEqual("line-10", lines[0], "应丢弃最早的 10 行");
            Assert.AreEqual("line-59", lines[49]);
        }

        [Test]
        public void OnDisable_StopsCollecting_OnEnableResumes()
        {
            var onEnable = typeof(ConsoleToScreen).GetMethod("OnEnable",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var onDisable = typeof(ConsoleToScreen).GetMethod("OnDisable",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

            LogAssert.Expect(LogType.Log, "before");
            Debug.Log("before");

            // 编辑模式下 SetActive 不触发生命周期回调，直接调 OnDisable/OnEnable 模拟
            onDisable.Invoke(_console, null);
            LogAssert.Expect(LogType.Log, "while-disabled");
            Debug.Log("while-disabled");

            onEnable.Invoke(_console, null);
            LogAssert.Expect(LogType.Log, "after");
            Debug.Log("after");

            var log = CurrentLog();
            StringAssert.Contains("before", log);
            StringAssert.DoesNotContain("while-disabled", log, "禁用期间不应收集日志");
            StringAssert.Contains("after", log, "重新启用后应继续收集");
        }
    }
}
