using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace valheimCLI
{
    // Finds and removes Harmony prefixes, postfixes and finalizers whose IL references a field or
    // method that the running game does not have. Such a patch throws MissingFieldException or
    // MissingMethodException on every call, so the patched method never runs.
    internal static class BrokenPatchRepair
    {
        private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(field => field.GetValue(null))
            .OfType<OpCode>()
            .ToDictionary(opCode => opCode.Value);

        internal static List<string> RemoveUnresolvablePatches(MethodBase original)
        {
            List<string> removed = new();
            Patches? info = Harmony.GetPatchInfo(original);
            if (info == null)
            {
                return removed;
            }

            foreach (Patch patch in info.Prefixes.Concat(info.Postfixes).Concat(info.Finalizers))
            {
                string? missing = FindUnresolvableMember(patch.PatchMethod);
                if (missing == null)
                {
                    continue;
                }

                new Harmony(patch.owner).Unpatch(original, patch.PatchMethod);
                removed.Add($"{patch.owner}:{patch.PatchMethod.DeclaringType?.FullName}.{patch.PatchMethod.Name} ({missing})");
            }

            return removed;
        }

        private static string? FindUnresolvableMember(MethodInfo method)
        {
            byte[]? il = method.GetMethodBody()?.GetILAsByteArray();
            if (il == null)
            {
                return null;
            }

            Type[]? typeArguments = method.DeclaringType != null && method.DeclaringType.IsGenericType ? method.DeclaringType.GetGenericArguments() : null;
            Type[]? methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : null;
            int position = 0;
            while (position < il.Length)
            {
                short value = il[position++];
                if (value == 0xFE)
                {
                    value = unchecked((short)(0xFE00 | il[position++]));
                }

                if (!OpCodesByValue.TryGetValue(value, out OpCode opCode))
                {
                    return null;
                }

                if (opCode.OperandType == OperandType.InlineField || opCode.OperandType == OperandType.InlineMethod)
                {
                    int token = BitConverter.ToInt32(il, position);
                    try
                    {
                        if (opCode.OperandType == OperandType.InlineField)
                        {
                            method.Module.ResolveField(token, typeArguments, methodArguments);
                        }
                        else
                        {
                            method.Module.ResolveMethod(token, typeArguments, methodArguments);
                        }
                    }
                    catch (MissingMemberException ex)
                    {
                        return ex.Message;
                    }
                }

                position += OperandSize(opCode.OperandType, il, position);
            }

            return null;
        }

        private static int OperandSize(OperandType operandType, byte[] il, int position)
        {
            switch (operandType)
            {
                case OperandType.InlineNone:
                    return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                    return 1;
                case OperandType.InlineVar:
                    return 2;
                case OperandType.InlineI8:
                case OperandType.InlineR:
                    return 8;
                case OperandType.InlineSwitch:
                    return 4 + 4 * BitConverter.ToInt32(il, position);
                default:
                    return 4;
            }
        }
    }
}
