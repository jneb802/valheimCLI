using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;

namespace valheimCLI
{
    // Reads the IL of a method and finds the first field or method reference that the loaded
    // assemblies do not have. A method with such a reference throws MissingFieldException or
    // MissingMethodException each time it is called.
    internal static class UnresolvableMembers
    {
        private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(field => field.GetValue(null))
            .OfType<OpCode>()
            .ToDictionary(opCode => opCode.Value);

        // Returns the error message for the first unresolvable reference, or null when all references resolve.
        internal static string? Find(MethodInfo method)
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
                    // Mono (the Valheim runtime) throws MissingFieldException or MissingMethodException.
                    // .NET throws ArgumentOutOfRangeException for a field reference that does not resolve.
                    catch (Exception ex) when (ex is MissingMemberException || ex is ArgumentException)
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
