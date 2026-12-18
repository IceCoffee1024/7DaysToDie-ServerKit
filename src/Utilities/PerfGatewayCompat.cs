using System.Net;
using System.Net.Sockets;
using System.Reflection;

namespace SdtdServerKit.Utilities
{
    /// <summary>
    /// 与 0_7DTDPerfGateway (7DTDPerfCore / 7DTDPerfOpt / 7DTDPerfAntiCheat) 的零强耦合兼容适配工具。
    /// 通过反射检测运行环境，在未安装 PerfGateway 时保持 100% 原生行为。
    /// </summary>
    internal static class PerfGatewayCompat
    {
        private static readonly BindingFlags StaticAny = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

        private static bool _checkedCmdArgs;
        private static bool _hasStandbyCmdArg;

        private static Assembly? FindLoadedAssembly(string assemblySimpleName)
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (string.Equals(asm.GetName().Name, assemblySimpleName, StringComparison.OrdinalIgnoreCase))
                {
                    return asm;
                }
            }
            return null;
        }

        private static bool TryGetStaticBool(string assemblySimpleName, string typeFullName, string memberName, out bool value)
        {
            value = false;
            try
            {
                var asm = FindLoadedAssembly(assemblySimpleName);
                if (asm == null) return false;
                var type = asm.GetType(typeFullName, throwOnError: false);
                if (type == null) return false;

                var prop = type.GetProperty(memberName, StaticAny);
                if (prop != null)
                {
                    object? raw = prop.GetValue(null, null);
                    if (raw is bool b)
                    {
                        value = b;
                        return true;
                    }
                    if (raw is Func<bool> fn)
                    {
                        value = fn();
                        return true;
                    }
                }

                var field = type.GetField(memberName, StaticAny);
                if (field != null)
                {
                    object? raw = field.GetValue(null);
                    if (raw is bool b)
                    {
                        value = b;
                        return true;
                    }
                    if (raw is Func<bool> fn)
                    {
                        value = fn();
                        return true;
                    }
                }
            }
            catch
            {
            }
            return false;
        }

        private static bool HasStandbyCmdArg()
        {
            if (_checkedCmdArgs) return _hasStandbyCmdArg;
            try
            {
                foreach (string arg in Environment.GetCommandLineArgs())
                {
                    if (string.Equals(arg, "-perfstandby=1", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(arg, "--perfstandby=1", StringComparison.OrdinalIgnoreCase))
                    {
                        _hasStandbyCmdArg = true;
                        break;
                    }
                }
            }
            catch
            {
            }
            _checkedCmdArgs = true;
            return _hasStandbyCmdArg;
        }

        /// <summary>
        /// 是否已加载 0_7DTDPerfGateway / 7DTDPerfCore。
        /// </summary>
        public static bool IsPerfGatewayLoaded()
        {
            return FindLoadedAssembly("7DTDPerfCore") != null;
        }

        /// <summary>
        /// 当前进程是否处于 PerfGateway 热重启 Standby 备机模式。
        /// </summary>
        public static bool IsStandbyProcess()
        {
            if (TryGetStaticBool("7DTDPerfCore", "SevenDTDPerfCore.PerfModuleBus", "IsStandbyNode", out bool standby))
            {
                if (standby) return true;
            }
            if (TryGetStaticBool("7DTDPerfCore", "SevenDTDPerfCore.PerfCoreDll", "IsStandbyProcess", out bool coreStandby))
            {
                if (coreStandby) return true;
            }
            return HasStandbyCmdArg() && !IsCutoverPromoted();
        }

        /// <summary>
        /// Standby 进程是否已经完成 2PC 切流晋升为主节点。
        /// </summary>
        public static bool IsCutoverPromoted()
        {
            return TryGetStaticBool("7DTDPerfCore", "SevenDTDPerfCore.PerfModuleBus", "StandbyCutoverPromoted", out bool promoted)
                && promoted;
        }

        /// <summary>
        /// 当前是否处于 Standby 等待切流阶段。
        /// </summary>
        public static bool IsStandbyPendingCutover()
        {
            return IsStandbyProcess() && !IsCutoverPromoted();
        }

        /// <summary>
        /// 检测 7DTDPerfOpt 的 V0.0.2 坍塌卸载/掉落方块接管引擎是否处于启用状态。
        /// </summary>
        public static bool IsStabilityOffloadActive()
        {
            if (TryGetStaticBool("7DTDPerfCore", "SevenDTDPerfCore.PerfModuleBus", "IsExpStabilityOffload", out bool busStab) && busStab)
            {
                return true;
            }
            return TryGetStaticBool("7DTDPerfOpt", "SevenDTDPerfOpt.Opt", "ExpStabilityOffload", out bool optStab) && optStab;
        }

        /// <summary>
        /// 检测 7DTDPerfAntiCheat 的领地防护引擎（claim_guard）是否处于启用状态。
        /// </summary>
        public static bool IsClaimGuardActive()
        {
            return TryGetStaticBool("7DTDPerfAntiCheat", "SevenDTDPerfAntiCheat.AntiCheatSuite", "EnableClaimGuard", out bool enabled)
                && enabled;
        }

        /// <summary>
        /// 检测 TCP 端口是否已完全释放可绑定（优先复用 PerfModuleBus.IsPortFreeStrict）。
        /// </summary>
        public static bool IsTcpPortFree(int port)
        {
            if (port <= 0 || port > 65535) return true;

            try
            {
                var asm = FindLoadedAssembly("7DTDPerfCore");
                var type = asm?.GetType("SevenDTDPerfCore.PerfModuleBus", throwOnError: false);
                var method = type?.GetMethod("IsPortFreeStrict", StaticAny, null, new[] { typeof(int), typeof(bool), typeof(bool) }, null);
                if (method != null)
                {
                    object? res = method.Invoke(null, new object[] { port, true, false });
                    if (res is bool b)
                    {
                        return b;
                    }
                }
            }
            catch
            {
            }

            TcpListener? listener = null;
            try
            {
                listener = new TcpListener(IPAddress.Any, port);
                listener.Server.ExclusiveAddressUse = true;
                listener.Start();
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                try { listener?.Stop(); } catch { }
            }
        }

        /// <summary>
        /// 从形如 http://+:10244 或 http://0.0.0.0:10244/ 的 URL 解析端口号。
        /// </summary>
        public static int TryParsePortFromUrl(string? url)
        {
            if (string.IsNullOrWhiteSpace(url)) return 0;
            try
            {
                string normalized = url!.Replace("+", "localhost").Replace("*", "localhost");
                if (Uri.TryCreate(normalized, UriKind.Absolute, out var uri) && uri.Port > 0)
                {
                    return uri.Port;
                }
            }
            catch
            {
            }
            return 0;
        }
    }
}
