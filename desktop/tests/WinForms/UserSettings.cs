namespace RelativeProxy
{
    /// <summary>
    /// Хранилище настроек тестового редактора в памяти.
    /// </summary>
    internal static class UserSettings
    {
        /// <summary>
        /// Последний сохранённый план.
        /// </summary>
        public static TrafficPlan Saved
        {
            get; private set;
        }

        /// <summary>
        /// Запомнить план для проверки результата.
        /// </summary>
        /// <param name="plan">Правила маршрутизации.</param>
        public static void Save(TrafficPlan plan)
        {
            Saved = plan;
        }
    }
}
