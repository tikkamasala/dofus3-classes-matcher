using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace SourceMatcher.Models
{
    // JSON
    public class Root
    {
        public string version { get; set; }
        public List<File> files { get; set; }
    }

    public class File
    {
        public string name { get; set; }
        public Dictionary<string, ClassInfo> classes { get; set; }
    }

    public class ClassInfo
    {
        public string rename { get; set; }
        public List<Field> fields { get; set; }
        public List<Function> functions { get; set; }
    }

    public class Field
    {
        public string name { get; set; }
        public string rename { get; set; }
    }

    public class Function
    {
        public string name { get; set; }
        public string rename { get; set; }
        public List<string> candidates { get; set; }
    }

    // Parsing
    public class ClassData
    {
        public string Name { get; set; }
        public int BaseClassCount { get; set; }
        public List<string> FieldTypes { get; set; }
        public HashSet<(string Type, string Value)> ConstFields { get; set; }
        public List<string> MethodSignatures { get; set; }
        public int CompilerGeneratedMethodCount { get; set; }
        public int DependsOnServiceFieldCount { get; set; }
        public int NestedTypesCount { get; set; }
        public List<FunctionData> MethodsDetailed { get; set; }
        public ClassDeclarationSyntax SyntaxNode { get; set; }
        public INamedTypeSymbol Symbol { get; set; }
    }

    public class FunctionData
    {
        public string Name { get; set; }
        public string ReturnType { get; set; }
        public List<string> Parameters { get; set; }
        public IMethodSymbol Symbol { get; set; }
        public List<string> Modifiers { get; set; } = new List<string>();
    }
}
