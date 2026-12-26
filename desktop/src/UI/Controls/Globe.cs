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
        /// Показать только страны проверенных серверов, назначенных действующим группам.
        /// </summary>
        /// <param name="routes">Подтверждённые решения текущего сеанса.</param>
        /// <param name="checks">Последние измерения, включая проверки резерва.</param>
        /// <param name="capped">Ограниченные профили.</param>
        /// <returns>Устойчивый порядок независимо от последовательности сетевых событий.</returns>
        public string[] Active(IEnumerable<RouteDecision> routes, IReadOnlyDictionary<string, ExitReading> checks,
            ISet<string> capped)
        {
            var codes = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var route in routes)
            {
                string id = route.Selected;
                if (route.Pending || id == ExitRoute.Direct || id == ExitRoute.Block || capped.Contains(id))
                    continue;
                if (checks.TryGetValue(id, out var reading) && reading.Available &&
                    reading.Exit?.Country is string code && countries.ContainsKey(code))
                    codes.Add(code);
            }
            return codes.ToArray();
        }

        /// <summary>
        /// Ортографическая проекция. Центр по сумме векторов работает и на линии перемены дат.
        /// </summary>
        /// <param name="codes">Выбранные страны.</param>
        /// <param name="draw">Рисование видимой суши с глубиной и координатами в радиусах.</param>
        /// <returns>Метки на передней полусфере.</returns>
        public PointF[] Project(string[] codes, Action<float, float, float> draw)
        {
            var points = codes.Select(code => countries[code]).ToArray();
            double x = points.Sum(p => p.X);
            double y = points.Sum(p => p.Y);
            double z = points.Sum(p => p.Z);
            double yaw = points.Length == 0 ? .25 : Math.Atan2(x, z);
            double pitch = points.Length == 0 ? .43 : Math.Atan2(y, Math.Sqrt(x * x + z * z));
            // Для близких стран оставляем в кадре узнаваемые очертания материка.
            if (Math.Sqrt(x * x + y * y + z * z) > .94 * points.Length)
                pitch = Math.Max(-.6, Math.Min(.6, pitch));
            double east = Math.Sin(yaw), forward = Math.Cos(yaw);
            double north = Math.Sin(pitch), level = Math.Cos(pitch);

            void ProjectPoint(Point3 p, Action<float, float, float> plot)
            {
                double distance = p.X * east + p.Z * forward;
                double depth = p.Y * north + distance * level;
                if (depth <= 0)
                    return;
                plot((float)(p.X * forward - p.Z * east), (float)(distance * north - p.Y * level), (float)depth);
            }
            foreach (var p in land)
                ProjectPoint(p, draw);
            var markers = new List<PointF>();
            foreach (var p in points)
                ProjectPoint(p, (u, v, depth) => markers.Add(new PointF(u, v)));
            return markers.ToArray();
        }

        /// <summary>
        /// Декоративная дуга между странами. Контрольная точка остаётся внутри диска.
        /// </summary>
        /// <param name="from">Первое положение на проекции.</param>
        /// <param name="to">Второе положение на проекции.</param>
        /// <param name="t">Доля пути от нуля до единицы.</param>
        /// <returns>Точка квадратичной кривой в радиусах сферы.</returns>
        public static PointF Arc(PointF from, PointF to, float t)
        {
            float dx = to.X - from.X, dy = to.Y - from.Y;
            float length = (float)Math.Sqrt(dx * dx + dy * dy);
            if (length < .0001f)
                return from;
            float bend = Math.Min(.36f, Math.Max(.14f, length * .5f)) / length;
            if (dx < 0)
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
