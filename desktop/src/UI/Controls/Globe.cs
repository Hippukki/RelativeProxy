// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;

namespace RelativeProxy
{
    /// <summary>
    /// Точки суши и места подписей стран Natural Earth на единичной сфере.
    /// </summary>
    internal sealed class Globe
    {
        /// <summary>
        /// Декартовы координаты. Ось Y направлена к северному полюсу.
        /// </summary>
        internal readonly struct Point3
        {
            /// <summary>
            /// Восточная составляющая.
            /// </summary>
            public readonly double X;

            /// <summary>
            /// Северная составляющая.
            /// </summary>
            public readonly double Y;

            /// <summary>
            /// Направление нулевого меридиана на экваторе.
            /// </summary>
            public readonly double Z;

            /// <summary>
            /// Перевести градусы в координаты на сфере.
            /// </summary>
            /// <param name="lat">Широта.</param>
            /// <param name="lon">Долгота.</param>
            public Point3(double lat, double lon)
            {
                double phi = lat * Math.PI / 180;
                double lambda = lon * Math.PI / 180;
                X = Math.Cos(phi) * Math.Sin(lambda);
                Y = Math.Sin(phi);
                Z = Math.Cos(phi) * Math.Cos(lambda);
            }
        }

        /// <summary>
        /// Глобус не использует координаты пользователя и не получает адреса серверов.
        /// </summary>
        readonly Dictionary<string, Point3> countries = new Dictionary<string, Point3>();

        /// <summary>
        /// Равномерная сетка с меньшим числом точек у полюсов.
        /// </summary>
        readonly List<Point3> land = new List<Point3>();

        /// <summary>
        /// Прочитать встроенный файл один раз при создании карточки.
        /// </summary>
        public Globe()
        {
            using (var stream = typeof(Globe).Assembly.GetManifestResourceStream("RelativeProxy.globe.txt"))
            using (var input = new StreamReader(stream))
            {
                string line;
                while ((line = input.ReadLine()) != null)
                {
                    var fields = line.Split(' ');
                    double lat = double.Parse(fields[1], CultureInfo.InvariantCulture);
                    string data = fields[2];
                    if (fields[0] == "@")
                    {
                        for (int i = 0; i < data.Length; i++)
                            if (data[i] == 'x')
                                land.Add(new Point3(lat, (i + .5) * 360 / data.Length - 180));
                    }
                    else
                        countries.Add(fields[0], new Point3(lat, double.Parse(data, CultureInfo.InvariantCulture)));
                }
            }
        }

        /// <summary>
        /// Страна исходной сети и назначения. Один профиль в нескольких группах даёт одну дугу.
        /// </summary>
        internal sealed class Routes
        {
            /// <summary>
            /// Страна прямого соединения или отсутствие результата.
            /// </summary>
            public readonly string Origin;

            /// <summary>
            /// Уникальные пары страны и типа транспорта.
            /// </summary>
            public readonly (string Country, bool Proxy)[] Exits;

            /// <summary>
            /// Сохранить только обезличенные данные иллюстрации.
            /// </summary>
            /// <param name="origin">Страна исходной сети.</param>
            /// <param name="exits">Упорядоченные назначения.</param>
            public Routes(string origin = null, (string Country, bool Proxy)[] exits = null)
            {
                Origin = origin;
                Exits = exits ?? Array.Empty<(string, bool)>();
            }
        }

        /// <summary>
        /// Независимая дуга. Начало не зависит от порядка профилей.
        /// </summary>
        internal readonly struct Link
        {
            /// <summary>
            /// Исходная сеть.
            /// </summary>
            public readonly PointF Start;

            /// <summary>
            /// Выбранный сервер.
            /// </summary>
            public readonly PointF End;

            /// <summary>
            /// Прокси и VPN различаются цветом и стороной изгиба.
            /// </summary>
            public readonly bool Proxy;

            /// <summary>
            /// Связать две видимые точки.
            /// </summary>
            /// <param name="start">Исходная сеть.</param>
            /// <param name="end">Выход.</param>
            /// <param name="proxy">Признак прокси.</param>
            public Link(PointF start, PointF end, bool proxy)
            {
                Start = start;
                End = end;
                Proxy = proxy;
            }

            /// <summary>
            /// Линия и импульс используют одну кривую.
            /// </summary>
            /// <param name="t">Доля пути.</param>
            /// <returns>Точка в радиусах диска.</returns>
            public PointF At(float t) => Arc(Start, End, t, Proxy);
        }

        /// <summary>
        /// Видимые метки, дуги и суша в координатах единичного диска.
        /// </summary>
        internal sealed class Frame
        {
            /// <summary>
            /// Страны на передней полусфере.
            /// </summary>
            public readonly PointF[] Pins;

            /// <summary>
            /// Пути от сети пользователя до активных выходов.
            /// </summary>
            public readonly Link[] Links;

            /// <summary>
            /// Точки суши только видимой полусферы.
            /// </summary>
            public readonly PointF[] Land;

            /// <summary>
            /// Запомнить точки до следующего изменения карточки.
            /// </summary>
            /// <param name="pins">Видимые страны.</param>
            /// <param name="links">Дуги от исходной сети.</param>
            /// <param name="land">География полусферы.</param>
            public Frame(PointF[] pins, Link[] links, PointF[] land)
            {
                Pins = pins;
                Links = links;
                Land = land;
            }

            /// <summary>
            /// Увеличить глобус до границ карточки с запасом на свечение меток и изгиб дуг.
            /// </summary>
            /// <param name="area">Область справа от текста.</param>
            /// <returns>Положение диска, нижняя часть которого может уходить за край карточки.</returns>
            public RectangleF Fit(RectangleF area)
            {
                var points = Pins.Concat(Links.SelectMany(link =>
                    Enumerable.Range(1, 31).Select(i => link.At(i / 32f)))).DefaultIfEmpty().ToArray();
                float left = points.Min(p => p.X) - .14f, right = points.Max(p => p.X) + .14f;
                float top = points.Min(p => p.Y) - .14f, bottom = points.Max(p => p.Y) + .14f;
                float r = Math.Min(Math.Min(area.Width * .49f, area.Height * .95f),
                    Math.Min(area.Width / (right - left), area.Height / (bottom - top)));
                float x = Math.Max(-left * r, Math.Min(area.Width / 2, area.Width - right * r));
                float y = Math.Max(-top * r, Math.Min(r + area.Height * .045f, area.Height - bottom * r));
                return new RectangleF(area.X + x - r, area.Y + y - r, r * 2, r * 2);
            }
        }

        /// <summary>
        /// Отделить страну сети от подтверждённых назначений действующих групп.
        /// </summary>
        /// <param name="settings">Настройки запущенного сеанса.</param>
        /// <param name="routes">Подтверждённые решения текущего сеанса.</param>
        /// <param name="checks">Последние измерения, включая проверки резерва.</param>
        /// <param name="capped">Ограниченные профили.</param>
        /// <param name="origin">Результат разовой проверки при отсутствии прямого выхода.</param>
        /// <returns>Страны и транспорт без IP и названий профилей.</returns>
        public Routes Active(ClientSettings settings, IEnumerable<RouteDecision> routes,
            IReadOnlyDictionary<string, ExitReading> checks, ISet<string> capped, string origin)
        {
            var selected = new HashSet<string>(routes.Where(r => !r.Pending).Select(r => r.Selected));
            var exits = new HashSet<(string Country, bool Proxy)>();
            foreach (var profile in settings.Connections)
            {
                string id = profile.Id;
                if (!selected.Contains(id) || capped.Contains(id))
                    continue;
                if (checks.TryGetValue(id, out var reading) && reading.Available &&
                    reading.Exit?.Country is string code && countries.ContainsKey(code))
                    exits.Add((code, profile.Server.IsProxy));
            }
            if (exits.Count == 0)
                return new Routes();
            if (checks.TryGetValue(ExitRoute.Direct, out var direct))
                origin = direct.Available ? direct.Exit?.Country : null;
            if (origin != null && !countries.ContainsKey(origin))
                origin = null;
            return new Routes(origin, exits.OrderBy(e => e.Country, StringComparer.Ordinal).ThenBy(e => e.Proxy).ToArray());
        }

        /// <summary>
        /// Ортографическая проекция. Центр по сумме векторов работает и на линии перемены дат.
        /// </summary>
        /// <param name="routes">Страна сети и проверенные выходы.</param>
        /// <returns>Кадр с независимыми дугами, без соединения серверов друг с другом.</returns>
        public Frame Project(Routes routes)
        {
            var codes = routes.Exits.Select(e => e.Country);
            if (routes.Origin != null)
                codes = new[] { routes.Origin }.Concat(codes);
            var unique = codes.Distinct().ToArray();
            var points = unique.Select(code => countries[code]).ToArray();
            double x = points.Sum(p => p.X), y = points.Sum(p => p.Y), z = points.Sum(p => p.Z);
            double length = Math.Sqrt(x * x + y * y + z * z);
            if (points.Length == 3 && points.Any(p => x * p.X + y * p.Y + z * p.Z <= 0))
            {
                // Нормаль к плоскости трёх точек оставляет все три на одинаковой глубине.
                var a = points[0];
                var b = points[1];
                var c = points[2];
                x = (b.Y - a.Y) * (c.Z - a.Z) - (b.Z - a.Z) * (c.Y - a.Y);
                y = (b.Z - a.Z) * (c.X - a.X) - (b.X - a.X) * (c.Z - a.Z);
                z = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
                if (x * a.X + y * a.Y + z * a.Z < 0)
                {
                    x = -x;
                    y = -y;
                    z = -z;
                }
            }
            else if (routes.Origin != null && points.Length > 3)
            {
                var a = points[0];
                if (x * a.X + y * a.Y + z * a.Z < .25 * length)
                {
                    x = a.X;
                    y = a.Y;
                    z = a.Z;
                }
            }
            double yaw = points.Length == 0 ? .25 : Math.Atan2(x, z);
            double pitch = points.Length == 0 ? .43 : Math.Atan2(y, Math.Sqrt(x * x + z * z));
            if (length > .94 * points.Length)
                pitch = Math.Max(-.6, Math.Min(.6, pitch));
            double east = Math.Sin(yaw), forward = Math.Cos(yaw);
            double north = Math.Sin(pitch), level = Math.Cos(pitch);

            PointF? ProjectPoint(Point3 p)
            {
                double distance = p.X * east + p.Z * forward;
                if (p.Y * north + distance * level <= 0)
                    return null;
                return new PointF((float)(p.X * forward - p.Z * east), (float)(distance * north - p.Y * level));
            }

            var pins = unique.ToDictionary(code => code, code => ProjectPoint(countries[code]));
            var links = new List<Link>();
            if (routes.Origin != null && pins[routes.Origin] is PointF start)
                foreach (var exit in routes.Exits)
                    if (pins[exit.Country] is PointF end && start != end)
                        links.Add(new Link(start, end, exit.Proxy));
            return new Frame(pins.Values.Where(p => p.HasValue).Select(p => p.Value).ToArray(), links.Take(6).ToArray(),
                land.Select(ProjectPoint).Where(p => p.HasValue).Select(p => p.Value).ToArray());
        }

        /// <summary>
        /// Декоративная дуга между странами. Контрольная точка остаётся внутри диска.
        /// </summary>
        /// <param name="from">Первое положение на проекции.</param>
        /// <param name="to">Второе положение на проекции.</param>
        /// <param name="t">Доля пути от нуля до единицы.</param>
        /// <param name="proxy">Сторона изгиба для прокси и VPN.</param>
        /// <returns>Точка квадратичной кривой в радиусах сферы.</returns>
        static PointF Arc(PointF from, PointF to, float t, bool proxy)
        {
            float dx = to.X - from.X, dy = to.Y - from.Y;
            float length = (float)Math.Sqrt(dx * dx + dy * dy);
            if (length < .0001f)
                return from;
            float bend = Math.Min(.36f, Math.Max(.14f, length * .5f)) / length;
            if (!proxy)
                bend = -bend;
            float cx = (from.X + to.X) / 2 + dy * bend;
            float cy = (from.Y + to.Y) / 2 - dx * bend;
            float scale = Math.Max(1f, (float)Math.Sqrt(cx * cx + cy * cy));
            float s = 1 - t;
            return new PointF(s * s * from.X + 2 * t * s * cx / scale + t * t * to.X,
                s * s * from.Y + 2 * t * s * cy / scale + t * t * to.Y);
        }
    }
}
