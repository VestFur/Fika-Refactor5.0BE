using System;
using TMPro;
using UnityEngine;

namespace Fika.Core.Main.Utils;

/// <summary>
/// [48982] 字体兜底修复。
///
/// 背景：作者那份 UI 资源包（masterbundle）是 Unity 2022.3 时代烘的，里面的 TMP 文本
/// 按 GUID 引用 "Bender SDF" 字体。EFT 升到 Unity 6000.5.7f1 后这条跨版本的资产引用
/// 解析不出来，TMP_Text.font 在原生侧是 null；此后每次重建画布都会在
/// <c>TMPro.MaterialReference..ctor</c> 里抛 NullReferenceException，结果是文字根本画不出来。
///
/// 第一版按 <c>text.font != null</c> 判断"字体已有"，结果一条日志都没打 —— 说明托管侧拿到的
/// 是一个**非 null 的包装对象**（Unity 的 fake-null：引用在、原生对象已失效），CLR 判空看不出来。
/// 现在改成看 <c>Pointer</c>（原生指针为 0 即视为缺失），并把扫描结果写进日志，
/// 下次开机就能直接看到是"扫描没扫到"还是"假 null"。
/// </summary>
internal static class FikaFontRepair
{
    private static TMP_FontAsset _fallback;
    private static bool _searched;
    private static bool _reportedUse;
    private static bool _reportedFailure;
    private static bool _reportedScan;

    /// <summary>Unity 对象是否真的存在。只看引用不够：失效资产的包装对象仍然非 null。</summary>
    internal static bool IsMissing(UnityEngine.Object instance)
    {
        if (instance == null)
        {
            return true;
        }

        try
        {
            return instance.Pointer == IntPtr.Zero;
        }
        catch (Exception)
        {
            return true;
        }
    }

    /// <summary>给单个文本补字体。字体、字体材质、文本当前材质三层都活着才算完好。</summary>
    internal static void EnsureFont(TMP_Text text, string label)
    {
        if (IsMissing(text))
        {
            return;
        }

        try
        {
            var current = text.font;
            var fontUsable = !IsMissing(current) && !IsMissing(current.material);
            var materialUsable = !IsMissing(text.fontSharedMaterial);

            if (fontUsable && materialUsable)
            {
                return;
            }

            var font = FallbackFont();
            if (font == null)
            {
                ReportFailureOnce(label);
                return;
            }

            if (!fontUsable)
            {
                text.font = font;
            }

            text.fontSharedMaterial = font.material;
            text.SetAllDirty();

            if (!_reportedUse)
            {
                _reportedUse = true;
                FikaGlobals.LogWarning($"[FontRepair] replaced a missing TMP font/material on '{label}' with '{font.name}'. " +
                    "The bundled UI prefabs still reference the 2022.3-era font asset; re-baking the bundle on Unity 6.5 would fix this properly.");
            }
        }
        catch (Exception exception)
        {
            if (!_reportedFailure)
            {
                _reportedFailure = true;
                FikaGlobals.LogWarning($"[FontRepair] could not repair '{label}': {exception.GetType().Name}: {exception.Message}");
            }
        }
    }

    /// <summary>把一个 UI 子树里所有缺字体的文本补上。可反复调用。</summary>
    internal static void RepairHierarchy(GameObject root)
    {
        if (root == null)
        {
            return;
        }

        try
        {
            var texts = Collect(root, out var how);

            if (!_reportedScan)
            {
                _reportedScan = true;
                var probe = texts != null && texts.Length > 0 ? DescribeFont(texts[0]) : "n/a";
                FikaGlobals.LogWarning($"[FontRepair] scan of '{root.name}': {texts?.Length ?? 0} text(s) via {how}; first font {probe}");
            }

            if (texts == null || texts.Length == 0)
            {
                return;
            }

            for (var i = 0; i < texts.Length; i++)
            {
                EnsureFont(texts[i], root.name);
            }
        }
        catch (Exception exception)
        {
            if (!_reportedFailure)
            {
                _reportedFailure = true;
                FikaGlobals.LogWarning($"[FontRepair] hierarchy scan failed on '{root.name}': {exception.GetType().Name}: {exception.Message}");
            }
        }
    }

    /// <summary>先走泛型（TMP_Text 是抽象基类，若 il2cpp 侧没实例化就用非泛型重载兜底）。</summary>
    private static TMP_Text[] Collect(GameObject root, out string how)
    {
        try
        {
            var generic = root.GetComponentsInChildren<TMP_Text>(true);
            if (generic != null && generic.Length > 0)
            {
                how = "GetComponentsInChildren<TMP_Text>";
                return generic;
            }
        }
        catch (Exception)
        {
            // 落到下面的非泛型路径。
        }

        how = "GetComponentsInChildren(typeof(TMP_Text))";
        var components = root.GetComponentsInChildren(typeof(TMP_Text), true);
        if (components == null || components.Length == 0)
        {
            return null;
        }

        var result = new TMP_Text[components.Length];
        var count = 0;
        for (var i = 0; i < components.Length; i++)
        {
            var text = components[i].TryCast<TMP_Text>();
            if (IsMissing(text))
            {
                continue;
            }

            result[count++] = text;
        }

        if (count == result.Length)
        {
            return result;
        }

        var trimmed = new TMP_Text[count];
        Array.Copy(result, trimmed, count);
        return trimmed;
    }

    private static string DescribeFont(TMP_Text text)
    {
        try
        {
            var font = text.font;
            if (font == null)
            {
                return "null";
            }

            var material = font.material;
            var shared = text.fontSharedMaterial;
            return $"0x{font.Pointer.ToInt64():X} ('{font.name}'), material={(material == null ? "null" : $"0x{material.Pointer.ToInt64():X}")}, textMaterial={(shared == null ? "null" : $"0x{shared.Pointer.ToInt64():X}")}";
        }
        catch (Exception exception)
        {
            return "unreadable (" + exception.GetType().Name + ")";
        }
    }

    private static TMP_FontAsset FallbackFont()
    {
        if (_searched)
        {
            return _fallback;
        }

        _searched = true;

        try
        {
            var configured = TMP_Settings.defaultFontAsset;
            if (!IsMissing(configured) && !IsMissing(configured.material))
            {
                _fallback = configured;
                return _fallback;
            }

            if (!IsMissing(configured))
            {
                FikaGlobals.LogWarning($"[FontRepair] TMP_Settings.defaultFontAsset '{configured.name}' has no material; looking for another one.");
            }
        }
        catch (Exception)
        {
            // TMP_Settings 未初始化不是致命问题，继续往下找。
        }

        try
        {
            var texts = UnityEngine.Object.FindObjectsOfType<TextMeshProUGUI>(true);
            if (texts != null)
            {
                foreach (var candidate in texts)
                {
                    if (IsMissing(candidate))
                    {
                        continue;
                    }

                    var font = candidate.font;
                    if (!IsMissing(font) && !IsMissing(font.material))
                    {
                        _fallback = font;
                        break;
                    }
                }
            }
        }
        catch (Exception exception)
        {
            FikaGlobals.LogWarning($"[FontRepair] scene scan for a usable TMP font failed: {exception.GetType().Name}: {exception.Message}");
        }

        if (_fallback != null)
        {
            FikaGlobals.LogWarning($"[FontRepair] using '{_fallback.name}' (0x{_fallback.Pointer.ToInt64():X}) as the fallback TMP font.");
        }

        return _fallback;
    }

    private static void ReportFailureOnce(string label)
    {
        if (_reportedFailure)
        {
            return;
        }

        _reportedFailure = true;
        FikaGlobals.LogWarning($"[FontRepair] no usable TMP font was found for '{label}'; the text will stay invisible. " +
            "TMP_Settings.defaultFontAsset is missing and no other TMP text in the scene exposed a live font.");
    }
}
