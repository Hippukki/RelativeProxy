// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Runtime.Serialization;
using System.Text.RegularExpressions;

namespace RelativeProxy
{
    /// <summary>
    /// Один элемент правила с явным типом для однозначного переноса между устройствами.
    /// </summary>
    [DataContract]
    internal sealed class RouteMember
    {
        /// <summary>
        /// Тип объекта, включая платформу приложения.
        /// </summary>
        [DataMember(Name = "kind", IsRequired = true)]
        public string Kind { get; set; }

        /// <summary>
        /// Нормализованный домен, имя приложения или ключ сервиса.
        /// </summary>
        [DataMember(Name = "name", IsRequired = true)]
        public string Name { get; set; }

        /// <summary>
        /// Создать проверенный элемент маршрута.
        /// </summary>
        /// <param name="kind">Тип объекта, включая платформу приложения.</param>
        /// <param name="name">Название элемента.</param>
        public RouteMember(string kind, string name)
        {
            Kind = kind;
            Name = name;
            Validate();
        }

        /// <summary>
        /// Ключ сравнения, разделяющий пакеты Android и похожие имена сайтов.
        /// </summary>
        public string Key => Kind + "/" + Name;

        /// <summary>
        /// Проверить нормализацию значения.
        /// </summary>
        public void Validate()
        {
            ClientSettings.Require(Name != null && Name.Length <= 255);
            switch (Kind)
            {
                case "full":
                    ClientSettings.Require(V2FlyRelease.ValidHost(Name));
                    break;
                case "tld":
                    ClientSettings.Require(!Name.Contains(".") && V2FlyRelease.ValidHost(Name));
                    break;
                case "domain":
                    ClientSettings.Require(RouteEntry.Domain(Name) == Name);
                    break;
                case "windows":
                    ClientSettings.Require(RouteEntry.AppName(Name) == Name);
                    break;
                case "android":
                    ClientSettings.Require(Name != "app.relativeproxy" &&
                        Regex.IsMatch(Name, @"\A[a-zA-Z][a-zA-Z0-9_]*(\.[a-zA-Z][a-zA-Z0-9_]*)+\z"));
                    break;
                case "service":
                    ClientSettings.CheckId(Name);
                    break;
                default:
                    throw new System.IO.InvalidDataException("Rule type");
            }
        }
    }
}
