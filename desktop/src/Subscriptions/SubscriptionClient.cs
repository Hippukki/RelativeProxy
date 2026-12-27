// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RelativeProxy
{
    /// <summary>
    /// Получение списка серверов по HTTPS без перенаправления личной ссылки, cookies и записи содержимого на диск.
    /// </summary>
    internal static class SubscriptionClient
    {
        /// <summary>
        /// Один транспорт для обновлений без автоматической передачи данных входа другому узлу.
        /// </summary>
        static readonly HttpClient Http = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = false,
            UseDefaultCredentials = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        })
        { Timeout = Timeout.InfiniteTimeSpan };

        /// <summary>
        /// Проверить ссылку до обращения к сети, исключить локальные схемы и фрагмент браузера.
        /// </summary>
        /// <param name="value">Проверяемое значение.</param>
        /// <returns>Нормализованный адрес без клиентского фрагмента.</returns>
        public static Uri Address(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 8192 || value.Any(char.IsControl) ||
                !Uri.TryCreate(value.Trim(), UriKind.Absolute, out var address) || address.Scheme != "https" ||
                address.IsLoopback || address.UserInfo.Length != 0 || address.Host.Length == 0 || address.Port < 1 ||
                IPAddress.TryParse(address.Host.Trim('[', ']'), out var ip) && !Profile.Allowed(ip))
                throw new DisplayError("Вставьте выданную провайдером ссылку HTTPS без логина в адресе.");
            return new UriBuilder(address) { Fragment = "" }.Uri;
        }

        /// <summary>
        /// Не повторять автоматический запрос чаще раза в сутки после успеха и раза в час после ошибки.
        /// </summary>
        /// <param name="source">Сведения о подписке.</param>
        /// <param name="now">Текущее время UTC в секундах Unix.</param>
        /// <returns>Истина, когда разрешено и требуется автоматическое обновление.</returns>
        public static bool Due(SubscriptionRecord source, long now) => source.Auto && source.Url != null &&
            now - source.LastAttempt >= (source.LastAttempt > source.LastSuccess ? 3600 : 86400);

        /// <summary>
        /// Сформировать запрос без аппаратных данных. Для каждого поставщика использовать отдельный HWID.
        /// </summary>
        /// <param name="source">Проверяемая ссылка и разрешение пользователя на привязку.</param>
        /// <param name="readKey">Загрузка локального ключа только после согласия.</param>
        /// <returns>Запрос без переноса заголовков на другие подписки.</returns>
        internal static HttpRequestMessage Request(SubscriptionRecord source, Func<byte[]> readKey)
        {
            var address = Address(source.Url);
            var request = new HttpRequestMessage(HttpMethod.Get, address);
            request.Headers.UserAgent.ParseAdd("RelativeProxy/1");
            if (!source.SendDeviceId)
                return request;

            byte[] key = null;
            try
            {
                key = readKey();
                if (key.Length != 32)
                    throw new InvalidDataException();
                using (var mac = new HMACSHA256(key))
                {
                    var origin = address.GetLeftPart(UriPartial.Authority).ToLowerInvariant();
                    var hash = mac.ComputeHash(Encoding.UTF8.GetBytes(origin));
                    request.Headers.Add("X-HWID", BitConverter.ToString(hash, 0, 16).Replace("-", ""));
                }
                request.Headers.Add("X-Device-OS", "Windows");
                return request;
            }
            catch (Exception)
            {
                request.Dispose();
                throw new DisplayError("Не удалось получить идентификатор устройства. Проверьте локальное хранилище.");
            }
            finally
            {
                if (key != null)
                    Array.Clear(key, 0, key.Length);
            }
        }

        /// <summary>
        /// Отличить отказ провайдера от списка серверов, даже если получены HTTP 200 и корректные ссылки.
        /// </summary>
        /// <param name="response">Ответ поставщика до чтения тела.</param>
        /// <param name="sentDeviceId">Для этого запроса уже использован HWID.</param>
        /// <param name="cancel">Сигнал отмены чтения тела ответа.</param>
        /// <returns>Запрос привязки устройства или проверенный список.</returns>
        internal static async Task<SubscriptionPreview> Read(HttpResponseMessage response, bool sentDeviceId,
            CancellationToken cancel)
        {
            int code = (int)response.StatusCode;
            if (!response.IsSuccessStatusCode && code != 403 && code != 404)
                throw new DisplayError(Explain(code));
            bool Flag(string name) => response.Headers.TryGetValues(name, out var values) &&
                values.Any(value => string.Equals(value.Trim(), "true", StringComparison.OrdinalIgnoreCase));

            // Старый флаг limit приходит и при отсутствии HWID. Сначала проверяем точную причину.
            bool full = Flag("x-hwid-max-devices-reached");
            if (!full && Flag("x-hwid-not-supported"))
            {
                if (sentDeviceId)
                    throw new DisplayError("Провайдер не принял идентификатор устройства. Обратитесь в поддержку подписки.");
                return new SubscriptionPreview(requiresDeviceId: true);
            }
            if (full || Flag("x-hwid-limit"))
                throw new DisplayError("Достигнут лимит устройств. Удалите старое устройство у провайдера и повторите проверку.");
            if (!response.IsSuccessStatusCode)
                throw new DisplayError(Explain(code));
            string usage = response.Headers.TryGetValues("subscription-userinfo", out var fields)
                ? fields.FirstOrDefault() : null;
            if (response.Content.Headers.ContentLength > SubscriptionParser.MaxBytes)
                throw new DisplayError("Ответ поставщика слишком большой.");
            using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
            using (cancel.Register(input.Dispose))
                return SubscriptionParser.Parse(await Read(input, cancel).ConfigureAwait(false), usage);
        }

        /// <summary>
        /// Проверить полный ответ с общим предельным временем чтения тела.
        /// </summary>
        /// <param name="source">Подписка с разрешениями для её текущей ссылки.</param>
        /// <param name="readKey">Загрузка ключа установки для разрешённой привязки.</param>
        /// <param name="cancel">Сигнал отмены операции.</param>
        /// <returns>Проверенный список и метаданные подписки.</returns>
        public static async Task<SubscriptionPreview> Check(SubscriptionRecord source, Func<byte[]> readKey,
            CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(25));
                try
                {
                    using (var request = Request(source, readKey))
                    using (var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                        deadline.Token).ConfigureAwait(false))
                        return await Read(response, source.SendDeviceId, deadline.Token).ConfigureAwait(false);
                }
                catch (DisplayError) { throw; }
                catch (Exception)
                {
                    cancel.ThrowIfCancellationRequested();
                    throw new DisplayError(deadline.IsCancellationRequested
                        ? "Поставщик не ответил вовремя. Повторите проверку позже."
                        : "Не удалось получить список. Проверьте ссылку и подключение к интернету.");
                }
            }
        }

        /// <summary>
        /// Ограничить объём уже распакованного ответа и проверить кодировку UTF-8.
        /// </summary>
        /// <param name="input">Поток тела ответа.</param>
        /// <param name="cancel">Сигнал отмены операции.</param>
        /// <returns>Текст ответа в UTF-8 в пределах лимита.</returns>
        internal static async Task<string> Read(Stream input, CancellationToken cancel)
        {
            var buffer = new byte[16384];
            using (var result = new MemoryStream())
            {
                try
                {
                    int count;
                    while ((count = await input.ReadAsync(buffer, 0, buffer.Length, cancel).ConfigureAwait(false)) != 0)
                    {
                        if (result.Length + count > SubscriptionParser.MaxBytes)
                            throw new DisplayError("Ответ поставщика слишком большой.");
                        result.Write(buffer, 0, count);
                    }
                    return new UTF8Encoding(false, true).GetString(result.GetBuffer(), 0, (int)result.Length);
                }
                finally
                {
                    Array.Clear(buffer, 0, buffer.Length);
                    Array.Clear(result.GetBuffer(), 0, (int)result.Length);
                }
            }
        }

        /// <summary>
        /// Объяснить код HTTP, не включая ответ сервера или ссылку.
        /// </summary>
        /// <param name="code">Код ответа HTTP.</param>
        /// <returns>Подсказка о повторной попытке или проверке доступа.</returns>
        internal static string Explain(int code)
        {
            if (code >= 300 && code < 400)
                return "Провайдер перенаправляет запрос. Запросите у него прямую ссылку HTTPS.";
            if (code == 401 || code == 403)
                return "Провайдер отказал в доступе. Проверьте срок действия и ограничения на устройства.";
            if (code == 404 || code == 410)
                return "Провайдер не нашёл эту подписку. Уточните ссылку и срок действия.";
            if (code == 429)
                return "Слишком много запросов. Повторите проверку позже.";
            return "Поставщик недоступен (HTTP " + code + "). Повторите попытку.";
        }
    }
}
