package app.relativeproxy

/**
 * Ошибка пользовательского ввода с пояснением для формы.
 *
 * @param message Текст ошибки.
 */
internal class DisplayIssue(message: String) : Exception(message)
