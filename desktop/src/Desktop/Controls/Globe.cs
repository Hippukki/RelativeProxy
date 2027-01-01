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

            /// <summary>
            /// Задать направление камеры или нормаль к плоскости маршрута.
            /// </summary>
            /// <param name="x">Восточная составляющая.</param>
            /// <param name="y">Северная составляющая.</param>
            /// <param name="z">Составляющая вдоль нулевого меридиана.</param>
            public Point3(double x, double y, double z)
            {
                X = x;
                Y = y;
                Z = z;
            }

            /// <summary>
            /// Найти проекцию на заданное направление.
            /// </summary>
            /// <param name="other">Второй вектор.</param>
            /// <returns>Скалярное произведение.</returns>
            public double Dot(Point3 other) => X * other.X + Y * other.Y + Z * other.Z;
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
        internal sealed class Link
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
            /// Прокси и VPN различаются цветом и высотой дуги.
            /// </summary>
            public readonly bool Proxy;

            /// <summary>
            /// Код выхода для подсветки маршрута при наведении на строку обзора.
            /// </summary>
            public readonly string Country;

            /// <summary>
            /// Одна ломаная для границ кадра, фоновой линии и импульса.
            /// </summary>
            public readonly PointF[] Points;

            /// <summary>
            /// Пройденное расстояние в радиусах от начала до каждого отсчёта.
            /// </summary>
            readonly float[] distance;

            /// <summary>
            /// Построить дугу Безье в плоскости проекции.
            /// </summary>
            /// <param name="start">Метка исходной страны.</param>
            /// <param name="end">Метка подтверждённого выхода.</param>
            /// <param name="proxy">Янтарная дуга для прокси, голубая для VPN.</param>
            /// <param name="paired">Есть второе направление с близким азимутом.</param>
            /// <param name="country">Страна выбранного выхода.</param>
            public Link(PointF start, PointF end, bool proxy, bool paired, string country)
            {
                Country = country;
                Start = start;
                End = end;
                Proxy = proxy;
                // Задаём форму слева направо. При смене сторон разворачиваем только порядок обхода.
                bool reverse = start.X > end.X;
                var left = reverse ? end : start;
                var right = reverse ? start : end;
                float dx = right.X - left.X, dy = right.Y - left.Y;
                float length = (float)Math.Sqrt(dx * dx + dy * dy);
                float side = left.X * dy < left.Y * dx ? -1 : 1;

                // Управляющие точки в долях хорды: вдоль неё и наружу от центра Земли.
                // Разводим близкие направления по высоте. У коротких дуг ограничиваем вынос вершины.
                PointF first, second;
                if (paired && proxy)
                {
                    first = new PointF(.26f, .11f);
                    second = new PointF(.78f, .19f);
                }
                else if (paired)
                {
                    first = new PointF(.01f, .42f);
                    second = new PointF(.64f, .44f);
                }
                else if (proxy)
                {
                    first = new PointF(.01f, .49f);
                    second = new PointF(.66f, .31f);
                }
                else
                {
                    float reach = Math.Min(.75f / length, Math.Min(.26f + 2.9f * length, 1.55f));
                    first = new PointF(.17f, .87f * reach);
                    second = new PointF(1.06f, 1.15f * reach);
                }
                const int steps = 64;
                Points = new PointF[steps + 1];
                Points[0] = start;
                Points[steps] = end;
                for (int i = 1; i < steps; i++)
                {
                    float t = (reverse ? steps - i : i) / (float)steps;
                    float u = 1 - t, a = 3 * u * u * t, b = 3 * u * t * t;
                    float along = a * first.X + b * second.X + t * t * t;
                    float lift = side * (a * first.Y + b * second.Y);
                    Points[i] = new PointF(left.X + dx * along + dy * lift, left.Y + dy * along - dx * lift);
                }
                distance = new float[Points.Length];
                for (int i = 1; i <= steps; i++)
                {
                    float x = Points[i].X - Points[i - 1].X, y = Points[i].Y - Points[i - 1].Y;
                    distance[i] = distance[i - 1] + (float)Math.Sqrt(x * x + y * y);
                }
            }

            /// <summary>
            /// Найти точку по доле длины, чтобы свет не замедлялся на изгибе.
            /// </summary>
            /// <param name="t">Доля пройденного пути.</param>
            /// <returns>Точка на дуге в радиусах диска.</returns>
            public PointF At(float t)
            {
                if (t <= 0) return Start;
                if (t >= 1) return End;
                float target = t * distance[distance.Length - 1];
                int found = Array.BinarySearch(distance, target);
                if (found >= 0) return Points[found];
                int i = ~found;
                float f = (target - distance[i - 1]) / (distance[i] - distance[i - 1]);
                var a = Points[i - 1];
                var b = Points[i];
                return new PointF(a.X + (b.X - a.X) * f, a.Y + (b.Y - a.Y) * f);
            }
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
            /// Параллели и меридианы. Разрыв линии обозначает уход за горизонт.
            /// </summary>
            public readonly PointF?[][] Grid;

            /// <summary>
            /// Границы дуг с запасом на свечение в координатах проекции, общие для всех размеров окна.
            /// </summary>
            private readonly float left, right, top, bottom;

            /// <summary>
            /// Запомнить точки до следующего изменения карточки.
            /// </summary>
            /// <param name="pins">Видимые страны.</param>
            /// <param name="links">Дуги от исходной сети.</param>
            /// <param name="land">География полусферы.</param>
            /// <param name="grid">Географическая сетка.</param>
            public Frame(PointF[] pins, Link[] links, PointF[] land, PointF?[][] grid)
            {
                Pins = pins;
                Links = links;
                Land = land;
                Grid = grid;
                var points = pins.Concat(links.SelectMany(link => link.Points)).DefaultIfEmpty().ToArray();
                left = points.Min(p => p.X) - .10f;
                right = points.Max(p => p.X) + .10f;
                top = points.Min(p => p.Y) - .10f;
                bottom = points.Max(p => p.Y) + .10f;
            }

            /// <summary>
            /// Увеличить глобус до границ карточки с запасом на свечение меток и изгиб дуг.
            /// </summary>
            /// <param name="area">Область справа от текста.</param>
            /// <returns>Положение диска, нижняя часть которого может уходить за край карточки.</returns>
            public RectangleF Fit(RectangleF area)
            {
                // В широкой карточке виден горизонт, в узкой сохраняем округлость Земли.
                float radius = Math.Min(area.Width * .607f, area.Height * 1.35f);
                float aspect = Math.Min(.94f, area.Height * 1.023f / radius);
                float rx = Math.Min(radius, Math.Min(area.Width / (right - left), area.Height / ((bottom - top) * aspect)));
                float ry = rx * aspect;
                float x = Math.Max(-left * rx, Math.Min(area.Width / 2 - .18f * rx, area.Width - right * rx));
                float y = Math.Max(-top * ry, Math.Min(area.Height / 2 + .616f * ry, area.Height - bottom * ry));
                return new RectangleF(area.X + x - rx, area.Y + y - ry, rx * 2, ry * 2);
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
            // Если страны видны в исходном ракурсе, смена выхода не сдвигает материки.
            var initial = new Point3(14, -11);
            if (points.All(p => p.Y >= .20 && p.Dot(initial) >= .18))
            {
                yaw = Math.Atan2(initial.X, initial.Z);
                pitch = Math.Atan2(initial.Y, Math.Sqrt(initial.X * initial.X + initial.Z * initial.Z));
            }
            else if (routes.Origin != null && points.Length >= 2 && points.Length <= 3)
            {
                if (SideView(points) is Point3 view)
                {
                    yaw = Math.Atan2(view.X, view.Z);
                    pitch = Math.Atan2(view.Y, Math.Sqrt(view.X * view.X + view.Z * view.Z));
                }
            }
            else if (length > .94 * points.Length)
                pitch = Math.Max(-.6, Math.Min(.6, pitch));
            const double roll = 21 * Math.PI / 180;
            double tilt = Math.Sin(roll), upright = Math.Cos(roll);
            double east = Math.Sin(yaw), forward = Math.Cos(yaw);
            double north = Math.Sin(pitch), level = Math.Cos(pitch);

            PointF? ProjectPoint(Point3 p)
            {
                double distance = p.X * east + p.Z * forward;
                if (p.Y * north + distance * level <= 0)
                    return null;
                double u = p.X * forward - p.Z * east, v = distance * north - p.Y * level;
                return new PointF((float)(u * upright - v * tilt), (float)(u * tilt + v * upright));
            }

            var pins = unique.ToDictionary(code => code, code => ProjectPoint(countries[code]));
            var links = new List<Link>();
            if (routes.Origin != null && pins[routes.Origin] is PointF start)
            {
                var exits = routes.Exits.Where(e => pins[e.Country].HasValue && pins[e.Country].Value != start)
                    .Select(e => (End: pins[e.Country].Value, e.Proxy, e.Country)).Take(6).ToArray();
                foreach (var exit in exits)
                {
                    bool paired = exits.Any(e => e.Proxy != exit.Proxy && SameDirection(start, exit.End, e.End));
                    links.Add(new Link(start, exit.End, exit.Proxy, paired, exit.Country));
                }
            }
            var grid = new List<PointF?[]>();
            for (int lon = -180; lon < 180; lon += 15)
                grid.Add(Enumerable.Range(-18, 37).Select(i => ProjectPoint(new Point3(i * 5, lon))).ToArray());
            for (int lat = -75; lat <= 75; lat += 15)
                grid.Add(Enumerable.Range(-36, 73).Select(i => ProjectPoint(new Point3(lat, i * 5))).ToArray());
            return new Frame(pins.Values.Where(p => p.HasValue).Select(p => p.Value).ToArray(), links.ToArray(),
                land.Select(ProjectPoint).Where(p => p.HasValue).Select(p => p.Value).ToArray(), grid.ToArray());
        }

        /// <summary>
        /// Совпадающие или близкие направления из одной точки требуют разной высоты.
        /// </summary>
        /// <param name="start">Исходная сеть.</param>
        /// <param name="a">Первый выход.</param>
        /// <param name="b">Второй выход.</param>
        /// <returns>Угол между направлениями меньше примерно 32 градусов.</returns>
        static bool SameDirection(PointF start, PointF a, PointF b)
        {
            float x = a.X - start.X, y = a.Y - start.Y, u = b.X - start.X, v = b.Y - start.Y;
            return x * u + y * v > .85 * Math.Sqrt((x * x + y * y) * (u * u + v * v));
        }

        /// <summary>
        /// Показать самую длинную дугу сбоку. Снижаем наклон, пока все страны видны перед горизонтом.
        /// </summary>
        /// <param name="points">Исходная сеть и один или два разных выхода.</param>
        /// <returns>Направление взгляда или отсутствие подходящего наклона.</returns>
        static Point3? SideView(Point3[] points)
        {
            var a = points[0];
            var b = points.Skip(1).OrderBy(a.Dot).First();
            var middle = new Point3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
            var normal = new Point3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
            double distance = Math.Sqrt(middle.Dot(middle));
            double width = Math.Sqrt(normal.Dot(normal));
            if (width < 1e-8)
                return null;

            // Смотрим чуть южнее середины пути, чтобы вершина оказалась над глобусом.
            double side = normal.Y > 0 ? -1 : 1;
            for (int step = 12; step > 0; step--)
            {
                double offset = side * step * .145 * distance / width;
                var view = new Point3(middle.X + offset * normal.X, middle.Y + offset * normal.Y,
                    middle.Z + offset * normal.Z);
                double margin = Math.Min(.18, .3 * distance) * Math.Sqrt(view.Dot(view));
                if (points.All(p => p.Dot(view) >= margin))
                    return view;
            }
            return null;
        }
    }
}
