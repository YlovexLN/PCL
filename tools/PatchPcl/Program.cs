using System;
using System.Linq;
using System.Text;
using dnlib.DotNet;
using dnlib.DotNet.Emit;

internal static class Program
{
    private const string DeclarationXaml = @"<local:MyCard Title=""防骗提醒"" Margin=""0,0,0,15"" CanSwap=""False"">
    <StackPanel Margin=""25,40,23,11"">
        <TextBlock TextWrapping=""Wrap"" LineHeight=""17"" FontWeight=""Bold""
                   Text=""本工具完全免费。任何人以购买、付费或赞助为名向你收费，都是骗子，请勿上当受骗。"" />
    </StackPanel>
</local:MyCard>

<local:MyCard Title=""使用说明"" Margin=""0,0,0,15"" CanSwap=""True"">
    <StackPanel Margin=""25,40,23,11"">
        <TextBlock TextWrapping=""Wrap"" LineHeight=""17""
                   Text=""这是一个已经解除下载限制的 PCL 启动器，下载游戏、导入整合包都能正常用。详细说明见压缩包里的 使用与声明.txt。"" />
    </StackPanel>
</local:MyCard>";

    private static int Main(string[] args)
    {
        if (args.Length < 2)
        {
            Console.Error.WriteLine("usage: PatchPcl <input.exe> <output.exe>");
            return 2;
        }

        bool patchedKey = false;
        bool patchedTelemetry = false;

        using (var module = ModuleDefMD.Load(args[0]))
        {
            foreach (var type in module.GetTypes())
            {
                if (type.Name == "ModSecret")
                {
                    var getter = type.Methods.FirstOrDefault(m => m.Name == "get_HasDeveloperKey");
                    if (getter != null)
                    {
                        getter.Body = BuildBody(OpCodes.Ldc_I4_1, OpCodes.Ret);
                        patchedKey = true;
                        Console.WriteLine("patched: " + type.FullName + "::get_HasDeveloperKey -> ldc.i4.1; ret");
                    }
                }

                if (type.Name == "ModMain")
                {
                    var telemetry = type.Methods.FirstOrDefault(m => m.Name == "Telemetry");
                    if (telemetry != null)
                    {
                        telemetry.Body = BuildBody(OpCodes.Ret);
                        patchedTelemetry = true;
                        Console.WriteLine("patched: " + type.FullName + "::Telemetry -> ret");
                    }
                }
            }

            bool patchedType = PatchSettingDefault(module, "UiCustomType", 3);
            bool patchedPreset = PatchSettingDefault(module, "UiCustomPreset", 1);
            bool patchedXaml = PatchPresetXaml(module, "回声洞", DeclarationXaml);
            bool patchedLabel = PatchPresetLabel(module, "回声洞", "防骗卡");

            if (!patchedKey)
            {
                Console.Error.WriteLine("FAIL: ModSecret.get_HasDeveloperKey not found");
                return 3;
            }
            if (!patchedType || !patchedPreset)
            {
                Console.Error.WriteLine("FAIL: UiCustomType/UiCustomPreset default not found");
                return 3;
            }
            if (!patchedXaml)
            {
                Console.Error.WriteLine("FAIL: preset XAML string not found");
                return 3;
            }
            if (!patchedLabel)
            {
                Console.Error.WriteLine("FAIL: preset label not found");
                return 3;
            }

            module.Write(args[1]);
        }

        Console.WriteLine("telemetry patched: " + patchedTelemetry);

        using (var check = ModuleDefMD.Load(args[1]))
        {
            var type = check.GetTypes().FirstOrDefault(t => t.Name == "ModSecret");
            var getter = type == null ? null : type.Methods.FirstOrDefault(m => m.Name == "get_HasDeveloperKey");
            var ops = getter == null || getter.Body == null
                ? Array.Empty<string>()
                : getter.Body.Instructions.Select(i => i.OpCode.Name).ToArray();
            Console.WriteLine("verify get_HasDeveloperKey: [" + string.Join(", ", ops) + "]");
            if (ops.Length != 2 || ops[0] != "ldc.i4.1" || ops[1] != "ret")
            {
                Console.Error.WriteLine("FAIL: unexpected IL after patch");
                return 4;
            }

            bool xamlOk = false;
            foreach (var t in check.GetTypes())
            {
                foreach (var m in t.Methods)
                {
                    if (!m.HasBody) continue;
                    foreach (var i in m.Body.Instructions)
                    {
                        if (i.OpCode == OpCodes.Ldstr && i.Operand is string s && s.Contains("防骗提醒")) xamlOk = true;
                    }
                }
            }
            Console.WriteLine("verify declaration xaml: " + xamlOk);
            if (!xamlOk)
            {
                Console.Error.WriteLine("FAIL: declaration xaml not embedded");
                return 5;
            }

            if (!VerifySettingDefault(check, "UiCustomType", OpCodes.Ldc_I4_3) ||
                !VerifySettingDefault(check, "UiCustomPreset", OpCodes.Ldc_I4_1))
            {
                Console.Error.WriteLine("FAIL: settings default not patched");
                return 6;
            }
            Console.WriteLine("verify settings defaults: ok");

            bool labelOk = false;
            var banner = check.Resources.OfType<EmbeddedResource>()
                .FirstOrDefault(r => r.Name.ToString() == "Plain Craft Launcher 2.g.resources");
            if (banner != null)
            {
                var data = banner.CreateReader().ToArray();
                labelOk = ContainsBytes(data, Encoding.UTF8.GetBytes("防骗卡")) &&
                          !ContainsBytes(data, Encoding.UTF8.GetBytes("回声洞"));
            }
            Console.WriteLine("verify preset label: " + labelOk);
            if (!labelOk)
            {
                Console.Error.WriteLine("FAIL: preset label not patched");
                return 7;
            }
        }

        Console.WriteLine("OK");
        return 0;
    }

    private static bool PatchSettingDefault(ModuleDef module, string key, int value)
    {
        bool done = false;
        foreach (var type in module.GetTypes())
        {
            foreach (var method in type.Methods)
            {
                if (!method.HasBody) continue;
                var ins = method.Body.Instructions;
                for (int i = 0; i < ins.Count - 1; i++)
                {
                    if (ins[i].OpCode != OpCodes.Ldstr || !(ins[i].Operand is string s) || s != key) continue;
                    var next = ins[i + 1];
                    if (next.OpCode.Code != Code.Ldc_I4_0) continue;
                    next.OpCode = value == 1 ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_3;
                    done = true;
                    Console.WriteLine("patched: " + key + " default -> " + value);
                }
            }
        }
        return done;
    }

    private static bool VerifySettingDefault(ModuleDef module, string key, OpCode expected)
    {
        foreach (var type in module.GetTypes())
        {
            foreach (var method in type.Methods)
            {
                if (!method.HasBody) continue;
                var ins = method.Body.Instructions;
                for (int i = 0; i < ins.Count - 1; i++)
                {
                    if (ins[i].OpCode == OpCodes.Ldstr && ins[i].Operand is string s && s == key && ins[i + 1].OpCode == expected)
                    {
                        return true;
                    }
                }
            }
        }
        return false;
    }

    private static bool PatchPresetXaml(ModuleDef module, string title, string xaml)
    {
        bool done = false;
        foreach (var type in module.GetTypes())
        {
            if (type.Name != "PageLaunchRight") continue;
            foreach (var method in type.Methods)
            {
                if (!method.HasBody) continue;
                foreach (var instr in method.Body.Instructions)
                {
                    if (instr.OpCode != OpCodes.Ldstr) continue;
                    if (!(instr.Operand is string s)) continue;
                    if (!s.Contains("<local:MyCard") || !s.Contains(title)) continue;
                    instr.Operand = xaml;
                    done = true;
                    Console.WriteLine("patched: PageLaunchRight preset XAML -> declaration card");
                }
            }
        }
        return done;
    }

    private static bool PatchPresetLabel(ModuleDef module, string oldLabel, string newLabel)
    {
        var res = module.Resources.OfType<EmbeddedResource>()
            .FirstOrDefault(r => r.Name.ToString() == "Plain Craft Launcher 2.g.resources");
        if (res == null) return false;

        var data = res.CreateReader().ToArray();
        var oldBytes = Encoding.UTF8.GetBytes(oldLabel);
        var newBytes = Encoding.UTF8.GetBytes(newLabel);
        if (oldBytes.Length != newBytes.Length) return false;

        int replaced = 0;
        for (int i = 1; i <= data.Length - oldBytes.Length; i++)
        {
            if (data[i - 1] != oldBytes.Length) continue;
            bool match = true;
            for (int j = 0; j < oldBytes.Length; j++)
            {
                if (data[i + j] != oldBytes[j]) { match = false; break; }
            }
            if (!match) continue;
            Array.Copy(newBytes, 0, data, i, newBytes.Length);
            replaced++;
        }
        if (replaced == 0) return false;
        module.Resources.Remove(res);
        module.Resources.Add(new EmbeddedResource(res.Name, data, res.Attributes));
        Console.WriteLine("patched: preset label " + oldLabel + " -> " + newLabel + " (" + replaced + ")");
        return true;
    }

    private static bool ContainsBytes(byte[] data, byte[] pattern)
    {
        for (int i = 0; i <= data.Length - pattern.Length; i++)
        {
            bool match = true;
            for (int j = 0; j < pattern.Length; j++)
            {
                if (data[i + j] != pattern[j]) { match = false; break; }
            }
            if (match) return true;
        }
        return false;
    }

    private static CilBody BuildBody(params OpCode[] opCodes)
    {
        var body = new CilBody();
        body.InitLocals = false;
        body.MaxStack = 1;
        foreach (var opCode in opCodes)
        {
            body.Instructions.Add(Instruction.Create(opCode));
        }
        return body;
    }
}
