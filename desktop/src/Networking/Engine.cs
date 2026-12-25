// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;

namespace RelativeProxy
{
    /// <summary>
    /// Контроллер процесса sing-box и виртуального адаптера Windows.
    /// </summary>
    internal sealed class Engine : IDisposable
    {
        /// <summary>
        /// Поддерживаемая версия ядра.
        /// </summary>
        public const string Version = "1.14.10";

        /// <summary>
        /// Ожидаемая контрольная сумма SHA-256 ядра.
        /// </summary>
        const string ExpectedSha = "60b7336156e510111d69ebe58a82d3cef4f96450ee1c4aa65927bd2c4bf4f663";

        /// <summary>
        /// Путь к исполняемому файлу sing-box.
        /// </summary>
        internal static string PathToExe
        {
            get
            {
                return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "engine", "sing-box.exe");
            }
        }

        /// <summary>
        /// Создать объект задания Windows.
        /// </summary>
        /// <param name="attrs">Атрибуты безопасности.</param>
        /// <param name="name">Имя задания.</param>
        /// <returns>Дескриптор задания либо нулевой указатель.</returns>
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr CreateJobObject(IntPtr attrs, string name);

        /// <summary>
        /// Установить ограничения задания Windows.
        /// </summary>
        /// <param name="job">Дескриптор задания.</param>
        /// <param name="type">Класс сведений.</param>
        /// <param name="info">Указатель на структуру ограничений.</param>
        /// <param name="size">Размер структуры в байтах.</param>
        /// <returns>Истина при успешном применении.</returns>
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetInformationJobObject(IntPtr job, int type, IntPtr info, uint size);

        /// <summary>
        /// Включить дочерний процесс в задание.
        /// </summary>
        /// <param name="job">Дескриптор задания.</param>
        /// <param name="process">Дескриптор процесса.</param>
        /// <returns>Истина при успешном включении.</returns>
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

        /// <summary>
        /// Закрыть системный дескриптор.
        /// </summary>
        /// <param name="handle">Дескриптор задания.</param>
        /// <returns>Истина при успешном закрытии.</returns>
        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr handle);

        /// <summary>
        /// Дескриптор задания, ограничивающего срок жизни ядра.
        /// </summary>
        IntPtr job;

        /// <summary>
        /// Дочерний процесс sing-box.
        /// </summary>
        Process process;

        /// <summary>
        /// Последняя распознанная причина сбоя запуска.
        /// </summary>
        volatile string failure;

        /// <summary>
        /// Разбор сетевых событий текущего запуска при включённой передаче диагностики.
        /// </summary>
        readonly NetworkTrace trace;

        /// <summary>
        /// Получатель проверенных записей сетевого процесса.
        /// </summary>
        readonly Action<string, string> report;

        /// <summary>
        /// Подготовить запуск ядра с необязательной передачей диагностики.
        /// </summary>
        /// <param name="report">Получатель кода и данных сообщения или <see langword="null"/> для проверки без журнала.</param>
        public Engine(Action<string, string> report = null)
        {
            this.report = report;
            if (report != null)
                trace = new NetworkTrace();
        }

        /// <summary>
        /// Передать накопленные сетевые события главному процессу.
        /// </summary>
        /// <param name="includeTotals">Добавить сводку при наличии новых событий.</param>
        public void FlushDiagnostics(bool includeTotals = false)
        {
            trace?.Flush(report, includeTotals);
        }

        /// <summary>
        /// Безопасное пояснение к остановке ядра.
        /// </summary>
        public string Error
        {
            get
            {
                return failure ?? "Ядро остановилось. Проверьте поддержку Wintun и права администратора.";
            }
        }

        /// <summary>
        /// Признак работающего процесса ядра.
        /// </summary>
        public bool Running
        {
            get
            {
                return process != null && !process.HasExited;
            }
        }

        /// <summary>
        /// Проверить контрольную сумму ядра и удержать файл открытым.
        /// </summary>
        /// <returns>Поток, который вызывающий код закрывает после защищённой операции.</returns>
        /// <exception cref="DisplayError">Файл отсутствует или контрольная сумма не совпадает.</exception>
        public static FileStream OpenVerified()
        {
            if (!File.Exists(PathToExe))
                throw new DisplayError("Нет engine\\sing-box.exe. Распакуйте архив целиком.", EventId.EngineMissing);
            var file = new FileStream(PathToExe, FileMode.Open, FileAccess.Read, FileShare.Read);
            try
            {
                string hash;
                using (var hasher = SHA256.Create())
                    hash = BitConverter.ToString(hasher.ComputeHash(file)).Replace("-", "").ToLowerInvariant();
                if (hash != ExpectedSha)
                    throw new DisplayError("Контрольная сумма ядра не совпадает. Запуск отменён.", EventId.EngineHashMismatch);
                return file;
            }
            catch
            {
                file.Dispose();
                throw;
            }
        }

        /// <summary>
        /// Проверить конфигурацию или запустить ядро.
        /// </summary>
        /// <remarks>Параметры передаются через стандартный ввод после привязки процесса к заданию Windows.</remarks>
        /// <param name="profile">Профиль прокси.</param>
        /// <param name="ip">IP-адрес прокси.</param>
        /// <param name="check">Признак проверки конфигурации без запуска туннеля.</param>
        /// <param name="plan">Правила маршрутизации.</param>
        public void Start(Profile profile, IPAddress ip, bool check = false, TrafficPlan plan = null)
        {
            Start(TunnelConfig.Build(profile, ip, plan), check);
        }

        /// <summary>
        /// Передать собранную в сетевом процессе конфигурацию ядру и очистить буфер.
        /// </summary>
        /// <param name="data">Конфигурация UTF-8. После вызова повторно не используется.</param>
        /// <param name="check">Только проверить конфигурацию без изменения сети.</param>
        public void Start(byte[] data, bool check = false)
        {
            try
            {
                CreateWorkerJob();
                var child = new Process { StartInfo = StartInfo(check) };
                child.ErrorDataReceived += OnLine;
                child.OutputDataReceived += OnLine;
                using (OpenVerified())
                {
                    if (!child.Start())
                        throw new DisplayError("Не удалось запустить сетевое ядро.", EventId.EngineStartFailed);
                    process = child;
                }
                if (!AssignProcessToJobObject(job, child.Handle))
                    throw new Win32Exception();
                child.BeginErrorReadLine();
                child.BeginOutputReadLine();
                using (var stream = child.StandardInput.BaseStream)
                {
                    stream.Write(data, 0, data.Length);
                    stream.Flush();
                }
                if (check && (!child.WaitForExit(15000) || child.ExitCode != 0))
                    throw new DisplayError("Ядро отклонило конфигурацию.", EventId.EngineConfigFailed);
            }
            catch
            {
                Dispose();
                throw;
            }
            finally { Array.Clear(data, 0, data.Length); }
        }

        /// <summary>
        /// Создать задание, завершающее ядро при закрытии последнего дескриптора.
        /// </summary>
        void CreateWorkerJob()
        {
            job = CreateJobObject(IntPtr.Zero, null);
            if (job == IntPtr.Zero)
                throw new Win32Exception();
            // На x64 поле LimitFlags структуры JOBOBJECT_EXTENDED_LIMIT_INFORMATION начинается с байта 16.
            var info = Marshal.AllocHGlobal(144);
            try
            {
                Marshal.Copy(new byte[144], 0, info, 144);
                Marshal.WriteInt32(info, 16, 0x2000); // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                if (!SetInformationJobObject(job, 9, info, 144))
                    throw new Win32Exception();
            }
            finally { Marshal.FreeHGlobal(info); }
        }

        /// <summary>
        /// Подготовить параметры запуска sing-box.
        /// </summary>
        /// <param name="check">Признак проверки конфигурации без запуска туннеля.</param>
        /// <returns>Настройки дочернего процесса с перенаправленными потоками.</returns>
        static ProcessStartInfo StartInfo(bool check)
        {
            var startInfo = new ProcessStartInfo(PathToExe, (check ? "check" : "run") + " --disable-color -c stdin")
            {
                WorkingDirectory = Environment.SystemDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            };
            startInfo.EnvironmentVariables["PATH"] =
                Environment.SystemDirectory + ";" + Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            startInfo.EnvironmentVariables["NO_COLOR"] = "1";
            return startInfo;
        }

        /// <summary>
        /// Распознать ошибку ядра без сохранения исходной строки.
        /// </summary>
        /// <param name="sender">Процесс ядра.</param>
        /// <param name="eventArgs">Полученная строка вывода.</param>
        void OnLine(object sender, DataReceivedEventArgs eventArgs)
        {
            if (string.IsNullOrEmpty(eventArgs.Data))
                return;
            // В канал передаём только разобранные поля без исходных строк ядра.
            trace?.Observe(eventArgs.Data);
            if (eventArgs.Data.StartsWith("DEBUG[", StringComparison.Ordinal) ||
                eventArgs.Data.StartsWith("INFO[", StringComparison.Ordinal))
                return;
            var text = eventArgs.Data.ToLowerInvariant();
            if (text.Contains("x509:"))
                failure = "Проверьте сертификат и доменное имя HTTPS-прокси.";
            else if (text.Contains("407 proxy"))
                failure = "Прокси отклонил логин или пароль.";
            else if (text.Contains("fatal") && text.Contains("tun"))
                failure = "Не удалось создать TUN. Проверьте права и другие VPN.";
            else if (text.Contains("decode config"))
                failure = "Ошибка формата настроек ядра.";
        }

        /// <summary>
        /// Проверить занятость имени адаптера.
        /// </summary>
        /// <returns>Истина, если такой интерфейс уже существует.</returns>
        public static bool AdapterExists()
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Any(adapter => adapter.Name.Equals(TunnelConfig.Adapter, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Определить идентификатор готового адаптера.
        /// </summary>
        /// <returns>Идентификатор интерфейса с обоими адресами или ноль.</returns>
        public static ulong AdapterLuid()
        {
            var adapter = NetworkInterface.GetAllNetworkInterfaces()
                .FirstOrDefault(candidate => candidate.Name == TunnelConfig.Adapter &&
                    candidate.OperationalStatus == OperationalStatus.Up);
            if (adapter == null)
                return 0;
            var ips = adapter.GetIPProperties().UnicastAddresses.Select(ip => ip.Address).ToArray();
            if (!ips.Contains(IPAddress.Parse(TunnelConfig.V4)) || !ips.Contains(IPAddress.Parse(TunnelConfig.V6)))
                return 0;
            ulong luid;
            return Guard.ConvertInterfaceAliasToLuid(TunnelConfig.Adapter, out luid) == 0 ? luid : 0;
        }

        /// <summary>
        /// Дождаться готовности адаптера.
        /// </summary>
        /// <param name="cancelled">Проверка отмены запуска.</param>
        /// <returns>Идентификатор TUN или ноль при отмене.</returns>
        /// <exception cref="DisplayError">Ядро завершилось или адаптер не появился вовремя.</exception>
        public ulong WaitAdapter(Func<bool> cancelled)
        {
            var start = Stopwatch.StartNew();
            while (start.ElapsedMilliseconds < 25000)
            {
                if (cancelled())
                    return 0;
                if (!Running)
                    throw new DisplayError(Error, EventId.EngineExited);
                try
                {
                    var luid = AdapterLuid();
                    if (luid != 0)
                        return luid;
                }
                catch (NetworkInformationException) { }
                Thread.Sleep(180);
            }
            throw new DisplayError("Интерфейс TUN не появился. Проверьте Wintun и поддержку IPv6.", EventId.AdapterTimedOut);
        }

        /// <summary>
        /// Закрыть задание и дождаться остановки ядра.
        /// </summary>
        public void Dispose()
        {
            if (job != IntPtr.Zero)
            {
                CloseHandle(job);
                job = IntPtr.Zero;
            }
            if (process == null)
                return;
            try
            {
                if (!process.WaitForExit(2500))
                {
                    process.Kill();
                    if (!process.WaitForExit(3500))
                        throw new DisplayError("Не удалось остановить ядро. Перезагрузите Windows.", EventId.EngineStopFailed);
                }
                // Перед итоговой сводкой дожидаемся завершения обоих обработчиков вывода.
                process.WaitForExit();
            }
            finally
            {
                process.Dispose();
                process = null;
                FlushDiagnostics(includeTotals: true);
            }
        }
    }
}
