using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace UnityEditor.Rendering.Universal.Tests.ShadowCaching
{
    class ShadowMapCacheShaderCompilationTests
    {
        static readonly string[] k_ShaderPaths =
        {
            "Packages/com.unity.render-pipelines.universal/Shaders/Utils/ShadowMapCachePageCopy.shader",
        };

        static string FormatMessages(ShaderMessage[] messages)
        {
            return string.Join("\n", messages.Select(m => $"{m.severity}: {m.message} ({m.file}:{m.line})"));
        }

        [TestCaseSource(nameof(k_ShaderPaths))]
        public void Shader_CompiledForEditor_HasNoMessages(string path)
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            Assert.IsNotNull(shader, $"Could not load shader at {path}.");

            var material = new Material(shader);
            try
            {
                for (int pass = 0; pass < material.passCount; ++pass)
                    ShaderUtil.CompilePass(material, pass, true);
            }
            finally
            {
                Object.DestroyImmediate(material);
            }

            var messages = ShaderUtil.GetShaderMessages(shader);
            Assert.IsEmpty(messages, $"{path} has compiler messages:\n{FormatMessages(messages)}");
        }
    }
}
