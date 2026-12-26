// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

/// <summary>
/// Проверка документации собственных исходников, включая закрытые члены и тестовые проекты.
/// </summary>
internal static class DocumentationCheck
{
    /// <summary>
    /// Проверить наборы объявлений для клиента .NET Framework и тестов .NET 10.
    /// </summary>
    /// <param name="args">Путь к каталогу desktop из корня репозитория или текущий каталог по умолчанию.</param>
    /// <returns>Ноль при наличии исходников и отсутствии замечаний.</returns>
    static int Main(string[] args)
    {
        string root = args.SingleOrDefault() ?? ".";
        var files = new[] { "src", "bridge", "tests" }
            .SelectMany(folder => SourceFiles(Path.Combine(root, folder))).ToArray();
        var errors = new HashSet<string>();
        foreach (var file in files)
        {
            var text = SourceText.From(File.ReadAllText(file));
            CheckFile(file, text, errors, "NETFRAMEWORK");
            if (text.ToString().Contains("#if", StringComparison.Ordinal))
                CheckFile(file, text, errors, "NET5_0_OR_GREATER", "NET9_0_OR_GREATER", "NET10_0_OR_GREATER");
        }
        foreach (string error in errors.OrderBy(message => message))
            Console.Error.WriteLine(error);
        Console.WriteLine($"Проверено исходников C# — {files.Length}. Замечаний к документации — {errors.Count}.");
        return files.Length > 0 && errors.Count == 0 ? 0 : 1;
    }

    /// <summary>
    /// Перечислить исходные файлы без результатов сборки и сгенерированных привязок.
    /// </summary>
    /// <param name="directory">Проверяемый каталог собственных исходников.</param>
    /// <returns>Пути к исходникам текущего каталога и его подкаталогов.</returns>
    static IEnumerable<string> SourceFiles(string directory)
    {
        foreach (string file in Directory.EnumerateFiles(directory, "*.cs"))
            yield return file;
        foreach (string child in Directory.EnumerateDirectories(directory))
        {
            if (Path.GetFileName(child) is "bin" or "obj")
                continue;
            foreach (string file in SourceFiles(child))
                yield return file;
        }
    }

    /// <summary>
    /// Найти описания непосредственно перед объявлениями, в том числе перед атрибутами полей и свойств.
    /// </summary>
    /// <param name="file">Путь для диагностики.</param>
    /// <param name="text">Содержимое файла.</param>
    /// <param name="errors">Уникальные замечания по обеим платформам.</param>
    /// <param name="symbols">Активные директивы условной компиляции.</param>
    static void CheckFile(string file, SourceText text, ISet<string> errors, params string[] symbols)
    {
        var options = new CSharpParseOptions(documentationMode: DocumentationMode.Diagnose, preprocessorSymbols: symbols);
        var root = CSharpSyntaxTree.ParseText(text, options, file).GetRoot();
        foreach (var member in root.DescendantNodes().OfType<MemberDeclarationSyntax>())
        {
            if (member is BaseNamespaceDeclarationSyntax)
                continue;
            var comment = member.GetLeadingTrivia().Select(trivia => trivia.GetStructure())
                .OfType<DocumentationCommentTriviaSyntax>().LastOrDefault();
            var elements = comment?.Content.OfType<XmlElementSyntax>().ToArray() ?? Array.Empty<XmlElementSyntax>();
            string issue = Issue(member, elements, text);
            if (issue != null)
            {
                int line = text.Lines.GetLineFromPosition(member.SpanStart).LineNumber + 1;
                errors.Add($"{file}({line}) {issue}");
            }
        }
    }

    /// <summary>
    /// Проверить описание, параметры метода и возвращаемое значение. Частичному типу достаточно пояснения его роли.
    /// </summary>
    /// <param name="member">Объявление типа или члена.</param>
    /// <param name="elements">Корневые элементы XML-документации этого объявления.</param>
    /// <param name="text">Исходные строки файла.</param>
    /// <returns>Первое замечание по объявлению или отсутствие при успехе.</returns>
    static string Issue(MemberDeclarationSyntax member, XmlElementSyntax[] elements, SourceText text)
    {
        var summary = elements.FirstOrDefault(element => element.StartTag.Name.LocalName.ValueText == "summary");
        if (summary == null)
        {
            if (member is TypeDeclarationSyntax type && type.Modifiers.Any(SyntaxKind.PartialKeyword) &&
                elements.Any(element => element.StartTag.Name.LocalName.ValueText == "remarks"))
                return null;
            return "Добавьте описание summary.";
        }
        if (!SeparateLine(summary.StartTag, text) || !SeparateLine(summary.EndTag, text))
            return "Разместите открывающий и закрывающий теги summary на отдельных строках.";
        if (string.IsNullOrWhiteSpace(summary.Content.ToFullString().Replace("///", "")))
            return "Опишите назначение объявления в summary.";
        if (member is BaseMethodDeclarationSyntax method)
        {
            var names = elements.Where(element => element.StartTag.Name.LocalName.ValueText == "param")
                .SelectMany(element => element.StartTag.Attributes.OfType<XmlNameAttributeSyntax>())
                .Select(attribute => attribute.Identifier.Identifier.ValueText).ToHashSet();
            foreach (var parameter in method.ParameterList.Parameters)
                if (!names.Contains(parameter.Identifier.ValueText))
                    return $"Опишите параметр {parameter.Identifier.ValueText}.";
        }
        if (member is MethodDeclarationSyntax function && function.ReturnType.ToString() != "void" &&
            !elements.Any(element => element.StartTag.Name.LocalName.ValueText == "returns"))
            return "Опишите возвращаемое значение в returns.";
        return null;
    }

    /// <summary>
    /// Проверить отсутствие текста рядом с тегом на той же строке.
    /// </summary>
    /// <param name="tag">Открывающий или закрывающий тег описания.</param>
    /// <param name="text">Исходные строки файла.</param>
    /// <returns>Истина для отдельной строки документации с одним тегом.</returns>
    static bool SeparateLine(SyntaxNode tag, SourceText text)
    {
        string line = text.Lines.GetLineFromPosition(tag.SpanStart).ToString().Trim();
        return line.StartsWith("///", StringComparison.Ordinal) && line.Substring(3).Trim() == tag.ToString();
    }
}
