using System;
using System.Linq;
using dnlib.DotNet;
using dnlib.DotNet.Emit;

internal static class Program
{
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
                        getter.Body = BuildBody(module, OpCodes.Ldc_I4_1, OpCodes.Ret);
                        patchedKey = true;
                        Console.WriteLine("patched: " + type.FullName + "::get_HasDeveloperKey -> ldc.i4.1; ret");
                    }
                }

                if (type.Name == "ModMain")
                {
                    var telemetry = type.Methods.FirstOrDefault(m => m.Name == "Telemetry");
                    if (telemetry != null)
                    {
                        telemetry.Body = BuildBody(module, OpCodes.Ret);
                        patchedTelemetry = true;
                        Console.WriteLine("patched: " + type.FullName + "::Telemetry -> ret");
                    }
                }
            }

            if (!patchedKey)
            {
                Console.Error.WriteLine("FAIL: ModSecret.get_HasDeveloperKey not found");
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
        }

        Console.WriteLine("OK");
        return 0;
    }

    private static CilBody BuildBody(ModuleDef module, params OpCode[] opCodes)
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
