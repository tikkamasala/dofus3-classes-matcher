using System.Diagnostics;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using SourceMatcher.Models;

namespace SourceMatcher
{
    internal class Program
    {
        static void Main(string[] args)
        {
            //if (args.Length != 4)
            //{
            //    Console.WriteLine("Usage: SourceMatcher <previous types dir> <new types dir> <classes.json> <output directory>");
            //    return;
            //}

            var v1Path = args[0];
            var v2Path = args[1];
            var classesInput = args[2];
            var outputDir = args[3];

            // Read JSON string
            string json = System.IO.File.ReadAllText(classesInput);

            // Deserialize
            var root = JsonSerializer.Deserialize<Root>(json);

            using var definesWriter = OpenDefinesFile(outputDir);

            // Traverse
            foreach (var file in root.files)
            {
                var v1Classes = ParseClasses(v1Path + "\\" + file.name);
                var v2Classes = ParseClasses(v2Path + "\\" + file.name);

                foreach (var classEntry in file.classes)
                {
                    string className = classEntry.Key;
                    var classInfo = classEntry.Value;

                    Console.Write($"Class: {className}");

                    var scoredMatches = new List<(ClassData cls, double score)>();

                    var v1Class = v1Classes.FirstOrDefault(c => c.Name == className);
                    if (v1Class == null)
                    {
                        Console.WriteLine($"Class '{className}' not found in {v1Path + file.name}");
                        continue;
                    }

                    foreach (var cls in v2Classes)
                    {
                        var score = ComputeSimilarityScore(v1Class, cls);
                        scoredMatches.Add((cls, score));
                    }
                    var bestMatch = scoredMatches.OrderByDescending(m => m.score).First();

                    Console.WriteLine($" Best match: {bestMatch.cls.Name}");

                    var secondBestMatch = scoredMatches
                        .OrderByDescending(m => m.score)
                        .Skip(1)
                        .First();

                    if (bestMatch.score - secondBestMatch.score < 0.10)
                        Console.WriteLine(
                            $"Very close score between: {bestMatch.cls.Name} {bestMatch.score:F2} and {secondBestMatch.cls.Name} {secondBestMatch.score:F2}"
                        );

                    WriteDefine(definesWriter, classInfo.rename, bestMatch.cls.Name);

                    if ((classInfo.fields?.Count ?? 0) > 0)
                        MatchFields(className, classInfo, v1Class, bestMatch.cls);

                    if ((classInfo.functions?.Count ?? 0) > 0)
                        MatchFunctions(className, classInfo, v1Class, bestMatch.cls);
                }
            }
        }

        static StreamWriter OpenDefinesFile(string outputDir)
        {
            string definesPath = Path.Combine(outputDir, "Defines.h");
            return new StreamWriter(definesPath);
        }

        static void WriteDefine(StreamWriter writer, string macroName, string value)
        {
            if (!string.IsNullOrEmpty(macroName) && !string.IsNullOrEmpty(value))
            {
                writer.WriteLine($"#define {macroName}       \"{value}\"");
            }
        }

        public static Dictionary<string, string> MatchFields(
            string className,
            ClassInfo classInfo,
            ClassData classData,
            ClassData bestMatch
        )
        {
            var matches = new Dictionary<string, string>();

            var bestMatchFields = bestMatch.SyntaxNode.Members.OfType<FieldDeclarationSyntax>();
            var classFields = classData.SyntaxNode.Members.OfType<FieldDeclarationSyntax>();

            if (bestMatchFields.Count() != classFields.Count())
            {
                Console.WriteLine($"! Field count does not match for {className}");
                Console.WriteLine($"\t{className}: {classFields.Count()}");
                Console.WriteLine($"\t{bestMatch.Name}: {bestMatchFields.Count()}");

                Console.WriteLine($"${className}");
                foreach (var (field, index) in classFields.Select((f, i) => (f, i)))
                {
                    var fieldType = field.Declaration.Type.ToString();
                    foreach (var variable in field.Declaration.Variables)
                    {
                        Console.WriteLine(
                            $"[{index}] Field: {fieldType} {variable.Identifier.Text}"
                        );
                    }
                }

                Console.WriteLine($"${bestMatch.Name}");
                foreach (var (field, index) in bestMatchFields.Select((f, i) => (f, i)))
                {
                    var fieldType = field.Declaration.Type.ToString();
                    foreach (var variable in field.Declaration.Variables)
                    {
                        Console.WriteLine(
                            $"[{index}] Field: {fieldType} {variable.Identifier.Text}"
                        );
                    }
                }
            }
            else
            {
                var builtInTypes = new HashSet<string>
                {
                    "bool", "byte", "sbyte", "char", "decimal", "double", "float",
                    "int", "uint", "long", "ulong", "object", "short", "ushort", "string", "void"
                };

                foreach (var (field, index) in classFields.Select((f, i) => (f, i)))
                {
                    var classFieldType = field.Declaration.Type.ToString();
                    if (!builtInTypes.Contains(classFieldType))
                        classFieldType = "object";

                    // Corresponding field in bestMatch
                    var bestMatchField = bestMatchFields.ElementAt(index);
                    var bestMatchFieldType = bestMatchField.Declaration.Type.ToString();
                    if (!builtInTypes.Contains(bestMatchFieldType))
                        bestMatchFieldType = "object";

                    if (classFieldType != bestMatchFieldType)
                    {
                        Console.WriteLine($"\tWarning: Field types differ at index {index}: {classFieldType} vs {bestMatchFieldType}");
                    }
                }
            }

            return matches;
        }
        public class SyntheticMethod
        {
            public string Name { get; set; }
            public string ReturnType { get; set; }
            public List<string> Parameters { get; set; } = new List<string>();
            public List<string> Modifiers { get; set; } = new List<string>();
        }

        public static Dictionary<string, List<string>> MatchFunctions(
            string className,
            ClassInfo classInfo,
            ClassData classData,
            ClassData bestMatch
        )
        {
            var matches = new Dictionary<string, List<string>>();

            var builtInTypes = new HashSet<string>
            {
                "bool",
                "byte",
                "sbyte",
                "char",
                "decimal",
                "double",
                "float",
                "int",
                "uint",
                "long",
                "ulong",
                "object",
                "short",
                "ushort",
                "string",
                "void",
            };

            foreach (var queryMethodName in classInfo.functions)
            {
                // Combine methods and constructors into one collection
                var allFunctions = classData
                    .SyntaxNode.Members.Where(m =>
                        m is MethodDeclarationSyntax || m is ConstructorDeclarationSyntax
                    )
                    .ToList();

                // Find the query function
                var queryFunction = allFunctions.FirstOrDefault(f =>
                    (f is MethodDeclarationSyntax md && md.Identifier.Text == queryMethodName.name)
                    || (
                        f is ConstructorDeclarationSyntax cd
                        && cd.Identifier.Text == queryMethodName.name
                    )
                );

                if (queryFunction == null)
                {
                    Console.WriteLine($"\t\tFunction {queryMethodName.name} not found!");
                    continue;
                }

                // Get parameters, return type, and modifiers
                List<string> queryParamTypes;
                string returnType;
                List<string> queryModifiers;

                if (queryFunction is MethodDeclarationSyntax qm)
                {
                    queryParamTypes = qm
                        .ParameterList.Parameters.Select(p => p.Type?.ToString() ?? "void")
                        .ToList();
                    returnType = qm.ReturnType.ToString();
                    queryModifiers = qm.Modifiers.Select(m => m.Text).ToList();
                }
                else // ConstructorDeclarationSyntax qc
                {
                    queryParamTypes = ((ConstructorDeclarationSyntax)queryFunction)
                        .ParameterList.Parameters.Select(p => p.Type?.ToString() ?? "void")
                        .ToList();
                    returnType = className; // constructor "returns" the class itself conceptually
                    queryModifiers = ((ConstructorDeclarationSyntax)queryFunction)
                        .Modifiers.Select(m => m.Text)
                        .ToList();
                }

                Console.WriteLine(
                    $"\t\tFunction {queryMethodName.name} {returnType} {queryParamTypes.Count} [{string.Join(" ", queryModifiers)}]"
                );

                // Normalize query parameters for fallback
                var normalizedQueryParams = queryParamTypes
                    .Select(p => builtInTypes.Contains(p) ? p : "object")
                    .ToList();

                // --- First pass: exact return type ---
                var exactReturnTypeMatches = bestMatch
                    .MethodsDetailed.Where(method =>
                    {
                        bool sameReturnType = method.ReturnType == returnType;
                        bool sameParameters =
                            method.Parameters.Count == queryParamTypes.Count
                            && method.Parameters.SequenceEqual(queryParamTypes);
                        bool sameModifiers = method.Modifiers.SequenceEqual(queryModifiers);
                        return sameReturnType && sameParameters && sameModifiers;
                    })
                    .ToList();

                var matchesToUse = exactReturnTypeMatches;

                // --- Second pass: fallback to normalized "object" types if no exact match ---
                if (matchesToUse.Count == 0)
                {
                    matchesToUse = bestMatch
                        .MethodsDetailed.Where(method =>
                        {
                            bool sameReturnType =
                                (
                                    builtInTypes.Contains(method.ReturnType)
                                        ? method.ReturnType
                                        : "object"
                                ) == (builtInTypes.Contains(returnType) ? returnType : "object");

                            var normalizedParams = method
                                .Parameters.Select(p => builtInTypes.Contains(p) ? p : "object")
                                .ToList();

                            bool sameParameters =
                                normalizedParams.Count == normalizedQueryParams.Count
                                && normalizedParams.SequenceEqual(normalizedQueryParams);

                            bool sameModifiers = method.Modifiers.SequenceEqual(queryModifiers);

                            return sameReturnType && sameParameters && sameModifiers;
                        })
                        .ToList();
                }

                // Print all matches
                foreach (var method in matchesToUse)
                {
                    Console.WriteLine(
                        $"\t\t\t\t{method.Name} {method.ReturnType} ({method.Parameters.Count} params) [{string.Join(" ", method.Modifiers)}]"
                    );
                }

                // Optionally store matches in dictionary
                matches[queryMethodName.name] = matchesToUse.Select(m => m.Name).ToList();
            }

            return matches;
        }

        public static List<ClassData> ParseClasses(string filePath)
        {
            var code = System.IO.File.ReadAllText(filePath);
            var tree = CSharpSyntaxTree.ParseText(code);
            var root = tree.GetRoot();

            var compilation = CSharpCompilation.Create(
                "Analysis",
                new[] { tree },
                new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) }
            );

            var model = compilation.GetSemanticModel(tree);

            var classes = root.DescendantNodes()
                .OfType<ClassDeclarationSyntax>()
                .Select(cls =>
                {
                    int dependsOnServiceCount = cls
                        .Members.OfType<FieldDeclarationSyntax>()
                        .Count(f =>
                            f.AttributeLists.SelectMany(a => a.Attributes)
                                .Any(attr => attr.Name.ToString() == "DependsOnService")
                        );

                    var constFields = new HashSet<(string Type, string Value)>();
                    foreach (var field in cls.Members.OfType<FieldDeclarationSyntax>())
                    {
                        bool isConst = field.Modifiers.Any(m => m.IsKind(SyntaxKind.ConstKeyword));
                        if (!isConst)
                            continue;

                        var fieldType = field.Declaration.Type.ToString();
                        foreach (var v in field.Declaration.Variables)
                        {
                            string constValueString = v.Initializer?.Value?.ToString() ?? "null";
                            constFields.Add((fieldType, constValueString));
                        }
                    }

                    var methodSignatures = new List<string>();
                    var methodsDetailed = new List<FunctionData>();
                    int compilerGeneratedCount = 0;

                    foreach (var method in cls.Members.OfType<MethodDeclarationSyntax>())
                    {
                        var symbol = model.GetDeclaredSymbol(method);
                        if (symbol == null)
                            continue;

                        bool isCompilerGenerated =
                            symbol.IsImplicitlyDeclared
                            || symbol
                                .GetAttributes()
                                .Any(attr =>
                                    attr.AttributeClass?.ToDisplayString()
                                    == typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute).FullName
                                );

                        if (isCompilerGenerated)
                            compilerGeneratedCount++;

                        var returnType = method.ReturnType.ToString();
                        var methodName = method.Identifier.Text;
                        var parameters = method
                            .ParameterList.Parameters.Select(p => p.Type?.ToString() ?? "void")
                            .ToList();
                        methodSignatures.Add($"{returnType} ({string.Join(",", parameters)})");

                        methodsDetailed.Add(
                            new FunctionData
                            {
                                Name = methodName,
                                ReturnType = returnType,
                                Parameters = parameters,
                                Symbol = symbol,
                                Modifiers = method.Modifiers.Select(m => m.Text).ToList(),
                            }
                        );
                    }

                    var clsSymbol = model.GetDeclaredSymbol(cls);
                    return new ClassData
                    {
                        Name = cls.Identifier.Text,
                        BaseClassCount = cls.BaseList?.Types.Count ?? 0,
                        FieldTypes = cls
                            .Members.OfType<FieldDeclarationSyntax>()
                            .Select(f => f.Declaration.Type.ToString())
                            .ToList(),
                        ConstFields = constFields,
                        MethodSignatures = methodSignatures,
                        CompilerGeneratedMethodCount = compilerGeneratedCount,
                        DependsOnServiceFieldCount = dependsOnServiceCount,
                        NestedTypesCount = cls.Members.OfType<ClassDeclarationSyntax>().Count(),
                        MethodsDetailed = methodsDetailed,
                        SyntaxNode = cls,
                        Symbol = clsSymbol,
                    };
                })
                .ToList();

            return classes;
        }

        public static double ComputeSimilarityScore(ClassData c1, ClassData c2)
        {
            // Const fields similarity ratio
            int intersectConstCount = c1.ConstFields.Intersect(c2.ConstFields).Count();
            int maxConstCount = Math.Max(c1.ConstFields.Count, c2.ConstFields.Count);
            double constFieldsScore =
                maxConstCount > 0 ? (double)intersectConstCount / maxConstCount : 1.0;

            double inheritanceScore = (c1.BaseClassCount == c2.BaseClassCount) ? 1 : 0;

            // Fields similarity
            int len1 = c1.FieldTypes.Count;
            int len2 = c2.FieldTypes.Count;
            double fieldCountScore = 1.0 - (double)Math.Abs(len1 - len2) / Math.Max(len1, len2);
            var set1 = new HashSet<string>(c1.FieldTypes);
            var set2 = new HashSet<string>(c2.FieldTypes);
            int intersectCount = set1.Intersect(set2).Count();
            double overlapScore = (double)intersectCount / Math.Max(len1, len2);

            // Methods similarity
            int mLen1 = c1.MethodSignatures.Count;
            int mLen2 = c2.MethodSignatures.Count;
            double methodCountScore =
                1.0 - (double)Math.Abs(mLen1 - mLen2) / Math.Max(mLen1, mLen2);
            var mSet1 = new HashSet<string>(c1.MethodSignatures);
            var mSet2 = new HashSet<string>(c2.MethodSignatures);
            int mIntersectCount = mSet1.Intersect(mSet2).Count();
            double methodOverlapScore = (double)mIntersectCount / Math.Max(mLen1, mLen2);

            // Compiler-generated methods similarity
            int cg1 = c1.CompilerGeneratedMethodCount;
            int cg2 = c2.CompilerGeneratedMethodCount;
            double compilerGeneratedScore =
                (cg1 == cg2) ? 1.0 : 1.0 - (double)Math.Abs(cg1 - cg2) / Math.Max(cg1, cg2);

            // DependsOnService fields similarity
            int ds1 = c1.DependsOnServiceFieldCount;
            int ds2 = c2.DependsOnServiceFieldCount;
            double dependsOnServiceScore =
                (ds1 == ds2) ? 1.0 : 1.0 - (double)Math.Abs(ds1 - ds2) / Math.Max(ds1, ds2);

            // Nested types similarity
            int nt1 = c1.NestedTypesCount;
            int nt2 = c2.NestedTypesCount;
            double nestedTypesScore =
                (nt1 == nt2) ? 1.0 : 1.0 - (double)Math.Abs(nt1 - nt2) / Math.Max(nt1, nt2);

            double score =
                0.4 * constFieldsScore
                + 0.4 * inheritanceScore
                + 0.4 * dependsOnServiceScore
                + 0.4 * methodCountScore
                + 0.4 * nestedTypesScore
                + 0.1 * fieldCountScore
                + 0.1 * overlapScore
                + 0.05 * methodOverlapScore
                + 0.05 * compilerGeneratedScore;

            return score;
        }
    }
}
