using System;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Tests.Editor.FBXImporter
{
    // 소스 문자열로 소유권을 검사하는 테스트가 partial 파일 분리 뒤에도 클래스 전체를 보게 함.
    internal static class PartialClassSource
    {
        private static readonly string RuntimeSourceDirectory = Path.Combine(
            Directory.GetCurrentDirectory(), "Assets", "_Project", "Scripts", "FBXImporter");

        // 본 파일(ClassName.cs)과 partial 파일(ClassName.*.cs)을 이름순으로 합쳐 반환함.
        internal static string Read(string className)
        {
            string mainPath = Path.Combine(RuntimeSourceDirectory, className + ".cs");
            Assert.That(File.Exists(mainPath), Is.True, mainPath);
            return string.Concat(
                Directory.GetFiles(RuntimeSourceDirectory, className + ".*.cs")
                    .Where(path => !string.Equals(path, mainPath, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(path => path, StringComparer.Ordinal)
                    .Prepend(mainPath)
                    .Select(File.ReadAllText));
        }

        // 선언부터 그 메서드의 닫는 중괄호까지를 잘라 반환함. 블록 본문 메서드 전용(클래스 멤버 들여쓰기 8칸 기준, => 멤버에는 쓰지 않음).
        internal static string MethodBody(string source, string declaration)
        {
            int start = source.IndexOf(declaration, StringComparison.Ordinal);
            Assert.That(start, Is.GreaterThanOrEqualTo(0), declaration);
            int end = source.IndexOf("\n        }", start, StringComparison.Ordinal);
            Assert.That(end, Is.GreaterThan(start), declaration);
            return source.Substring(start, end - start);
        }

        // 메서드 본문 안에서 호출이 적힌 순서대로 나오는지 확인함.
        internal static void AssertCallOrder(string source, string declaration, params string[] orderedCalls)
        {
            string body = MethodBody(source, declaration);
            int searchFrom = declaration.Length;
            foreach (string call in orderedCalls)
            {
                int callIndex = body.IndexOf(call, searchFrom, StringComparison.Ordinal);
                Assert.That(callIndex, Is.GreaterThanOrEqualTo(0), $"{declaration} -> {call}");
                searchFrom = callIndex + call.Length;
            }
        }
    }
}
