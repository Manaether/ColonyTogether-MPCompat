using System;
using System.Reflection;

namespace MPCompat_LfsMainBar
{
    internal static class ClockSpeedBridge
    {
        private const string CtAssemblyName = "ColonyTogether.Prototype";
        private static Func<int?> speedGetter;

        public static bool HasBridge => speedGetter != null;

        public static void Init()
        {
            speedGetter = null;

            Assembly ctAssembly = null;
            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    if (string.Equals(asm.GetName().Name, CtAssemblyName, StringComparison.Ordinal))
                    {
                        ctAssembly = asm;
                        break;
                    }
                }
                catch
                {
                }
            }

            if (ctAssembly == null)
                return;

            Type ownSpeedType = ctAssembly.GetType("ColonyTogether.ColonyClockOwnSpeed", throwOnError: false);
            MethodInfo speedMethod = ownSpeedType?.GetMethod("Speed", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
            if (speedMethod != null && speedMethod.ReturnType == typeof(int?))
            {
                speedGetter = (Func<int?>)Delegate.CreateDelegate(typeof(Func<int?>), speedMethod);
            }
        }

        public static bool TryGetOwnSpeed(out int speed)
        {
            speed = 0;
            if (speedGetter == null)
                return false;

            int? value = speedGetter();
            if (!value.HasValue)
                return false;

            speed = value.Value;
            return true;
        }
    }
}
