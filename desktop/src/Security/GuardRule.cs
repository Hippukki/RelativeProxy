using System;

namespace RelativeProxy
{
    /// <summary>
    /// Описание фильтра до передачи в WFP.
    /// </summary>
    internal sealed class GuardRule
    {
        /// <summary>
        /// Номер правила в наборе клиента.
        /// </summary>
        public int Number;

        /// <summary>
        /// Идентификатор слоя.
        /// </summary>
        public Guid Layer;

        /// <summary>
        /// Назначение фильтра.
        /// </summary>
        public string Name;

        /// <summary>
        /// Признак разрешающего действия.
        /// </summary>
        public bool Allow;

        /// <summary>
        /// Условия сопоставления трафика.
        /// </summary>
        public Guard.Condition[] Conditions;

        /// <summary>
        /// Байты для передачи IPv6-адреса или идентификатора интерфейса по указателю.
        /// </summary>
        public byte[] Indirect;
    }
}
