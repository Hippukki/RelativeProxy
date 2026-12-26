// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace RelativeProxy
{
    /// <summary>
    /// Загрузка только официального файла выпуска через обычную сеть устройства.
    /// </summary>
    internal static class CatalogDownload
    {
        /// <summary>
        /// API запрашивается без учётных данных и без сведений о выбранных сервисах.
        /// </summary>
        internal const string Latest = "https://api.github.com/repos/v2fly/domain-list-community/releases/latest";

        /// <summary>
        /// Имя уже раскрытого списка, опубликованного вместе с контрольной суммой.
        /// </summary>
        const string Asset = "dlc.dat_plain.yml";

        /// <summary>
        /// Находит новую версию, не скачивая файл повторно при совпадении тега.
        /// </summary>
        /// <param name="current">Текущая версия.</param>
        /// <param name="rejected">Верхняя граница отклонённых тегов.</param>
        /// <param name="fetch">Загрузка по HTTPS с общей границей времени или локальный источник теста.</param>
        /// <returns>Проверенный выпуск и байты для записи либо отсутствие обновления.</returns>
        public static (V2FlyRelease Release, byte[] Bytes) Read(string current, string rejected, Func<string, int, byte[]> fetch)
        {
            var release = JObject.Parse(Encoding.UTF8.GetString(fetch(Latest, 128 * 1024)));
            string tag = (string)release["tag_name"];
            ClientSettings.Require(V2FlyRelease.ValidTag(tag) && (bool?)release["draft"] == false &&
                (bool?)release["prerelease"] == false && string.CompareOrdinal(tag, current) >= 0);
            if (tag == current || string.CompareOrdinal(tag, rejected) <= 0)
                return (null, null);
            string root = "https://github.com/v2fly/domain-list-community/releases/download/" + tag + "/";
            var assets = release["assets"];
            byte[] Download(string name, int maximum)
            {
                var asset = assets.Single(item => (string)item["name"] == name);
                int size = (int)asset["size"];
                ClientSettings.Require((string)asset["browser_download_url"] == root + name && size > 0 && size <= maximum);
                var content = fetch(root + name, size);
                string digest = (string)asset["digest"];
                ClientSettings.Require(content.Length == size && (digest == null || digest == "sha256:" + V2FlyRelease.Digest(content)));
                return content;
            }
            var checksum = Encoding.ASCII.GetString(Download(Asset + ".sha256sum", 256));
            ClientSettings.Require(Regex.IsMatch(checksum, @"\A[a-f0-9]{64} [ *]dlc\.dat_plain\.yml\r?\n?\z"));
            byte[] bytes = Download(Asset, V2FlyRelease.MaxBytes);
            return (new V2FlyRelease(tag, bytes, checksum.Substring(0, 64)), bytes);
        }

        /// <summary>
        /// Ограничивает время всех запросов одной попытки.
        /// </summary>
        /// <param name="current">Текущая версия.</param>
        /// <param name="rejected">Отклонённая версия.</param>
        /// <returns>Новый выпуск с байтами или пустой результат.</returns>
        public static (V2FlyRelease Release, byte[] Bytes) Check(string current, string rejected)
        {
            using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45)))
            using (var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            using (var client = new HttpClient(handler))
            {
                client.DefaultRequestHeaders.UserAgent.ParseAdd("RelativeProxy-Catalog/1");
                return Read(current, rejected, (url, limit) => Get(client, url, limit, deadline.Token));
            }
        }

        /// <summary>
        /// Проверяет каждый переход GitHub и не доверяет объявленному размеру.
        /// </summary>
        /// <param name="client">Клиент без cookies.</param>
        /// <param name="url">Фиксированный адрес GitHub.</param>
        /// <param name="limit">Предел байтов.</param>
        /// <param name="token">Отмена всей попытки.</param>
        /// <returns>Полный ответ.</returns>
        static byte[] Get(HttpClient client, string url, int limit, CancellationToken token)
        {
            var uri = new Uri(url);
            for (int hop = 0; hop <= 3; hop++)
            {
                using (var response = client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token).GetAwaiter().GetResult())
                {
                    if ((int)response.StatusCode >= 300 && (int)response.StatusCode < 400)
                    {
                        uri = new Uri(uri, response.Headers.Location);
                        ClientSettings.Require(uri.Scheme == "https" && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
                            (uri.Host == "github.com" || uri.Host == "release-assets.githubusercontent.com" ||
                            uri.Host == "objects.githubusercontent.com"));
                        continue;
                    }
                    ClientSettings.Require(response.StatusCode == HttpStatusCode.OK && !(response.Content.Headers.ContentLength > limit));
                    using (token.Register(response.Dispose))
                    using (var input = response.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
                    using (var output = new MemoryStream(limit))
                    {
                        var buffer = new byte[16384];
                        int size;
                        while ((size = input.Read(buffer, 0, buffer.Length)) != 0)
                        {
                            token.ThrowIfCancellationRequested();
                            ClientSettings.Require(output.Length + size <= limit);
                            output.Write(buffer, 0, size);
                        }
                        return output.ToArray();
                    }
                }
            }
            throw new InvalidDataException();
        }
    }
}
