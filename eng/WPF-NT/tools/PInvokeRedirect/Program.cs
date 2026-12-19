// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

// PInvokeRedirect: rewrites [DllImport(<library>)] extern methods into methods that forward to a managed class.
//
//   PInvokeRedirect --library <regex> --target <fully qualified class> [--methods a,b] [--defines A,B] [--dry-run] <file.cs>...
//
// Each matching
//     [DllImport(DllImport.MilCore, EntryPoint = "X")] internal static extern int Foo(int a, out IntPtr b);
// becomes
//     /* WPF NT: managed */ internal static int Foo(int a, out IntPtr b) => <target>.X(a, out b);
// The DllImport attribute (and [return: MarshalAs]) is removed; other attributes are kept. The entry point name
// (EntryPoint, or the method name) becomes the target method name. Prints one line per rewritten method:
//     <file>\t<containing type>\t<method>\t<entry point>

using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

string? library = null, target = null;
HashSet<string>? methods = null;
var defines = new List<string> { "NET", "PRESENTATION_CORE" };
bool dryRun = false;
var files = new List<string>();
for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--library": library = args[++i]; break;
        case "--target": target = args[++i]; break;
        case "--dry-run": dryRun = true; break;
        case "--methods": methods = new HashSet<string>(args[++i].Split(',')); break;
        case "--defines": defines.AddRange(args[++i].Split(',')); break;
        default: files.Add(args[i]); break;
    }
}

if (library is null || target is null || files.Count == 0)
{
    Console.Error.WriteLine("usage: PInvokeRedirect --library <regex> --target <class> [--dry-run] <file.cs>...");
    return 2;
}

var libraryRegex = new Regex(library);
foreach (string file in files)
{
    byte[] bytes = File.ReadAllBytes(file);
    bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
    string text = File.ReadAllText(file);
    var tree = CSharpSyntaxTree.ParseText(text, new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: defines));
    var rewriter = new Rewriter(libraryRegex, target, file, methods);
    SyntaxNode root = rewriter.Visit(tree.GetRoot());
    if (rewriter.Count > 0 && !dryRun)
    {
        File.WriteAllText(file, root.ToFullString(), new System.Text.UTF8Encoding(bom));
    }
}

return 0;

internal sealed class Rewriter(Regex library, string target, string file, HashSet<string>? methods) : CSharpSyntaxRewriter
{
    public int Count { get; private set; }

    public override SyntaxNode? VisitMethodDeclaration(MethodDeclarationSyntax node)
    {
        if (!node.Modifiers.Any(SyntaxKind.ExternKeyword) || (methods is not null && !methods.Contains(node.Identifier.Text)))
        {
            return node;
        }

        AttributeSyntax? dllImport = node.AttributeLists.SelectMany(l => l.Attributes)
            .FirstOrDefault(a => a.Name.ToString() is "DllImport" or "DllImportAttribute" or "System.Runtime.InteropServices.DllImport");
        if (dllImport?.ArgumentList is null || dllImport.ArgumentList.Arguments.Count == 0)
        {
            return node;
        }

        string libraryExpression = dllImport.ArgumentList.Arguments[0].Expression.ToString();
        if (!library.IsMatch(libraryExpression))
        {
            return node;
        }

        string entryPoint = node.Identifier.Text;
        foreach (AttributeArgumentSyntax arg in dllImport.ArgumentList.Arguments.Skip(1))
        {
            if (arg.NameEquals?.Name.Identifier.Text == "EntryPoint" && arg.Expression is LiteralExpressionSyntax literal)
            {
                entryPoint = literal.Token.ValueText;
            }
        }

        // Keep attribute lists other than the DllImport and [return: ...] marshalling ones.
        var lists = new SyntaxList<AttributeListSyntax>();
        foreach (AttributeListSyntax list in node.AttributeLists)
        {
            if (list.Target?.Identifier.IsKind(SyntaxKind.ReturnKeyword) == true)
            {
                continue;
            }

            var remaining = list.Attributes.Where(a => a != dllImport && a.Name.ToString() is not ("SuppressUnmanagedCodeSecurity" or "SuppressGCTransition")).ToList();
            if (remaining.Count > 0)
            {
                lists = lists.Add(list.WithAttributes(SyntaxFactory.SeparatedList(remaining)));
            }
        }

        // Parameters: drop marshalling attributes in place (keeping the original layout); forward with ref/out/in.
        ParameterListSyntax parameterList = node.ParameterList.ReplaceNodes(
            node.ParameterList.Parameters,
            (original, _) => original.AttributeLists.Count == 0
                ? original
                : original.WithAttributeLists(default).WithLeadingTrivia(original.GetLeadingTrivia()));
        var arguments = node.ParameterList.Parameters.Select(p =>
        {
            var argument = SyntaxFactory.Argument(SyntaxFactory.IdentifierName(p.Identifier.WithoutTrivia()));
            foreach (SyntaxToken modifier in p.Modifiers)
            {
                if (modifier.IsKind(SyntaxKind.RefKeyword) || modifier.IsKind(SyntaxKind.OutKeyword) || modifier.IsKind(SyntaxKind.InKeyword))
                {
                    argument = argument.WithRefKindKeyword(SyntaxFactory.Token(modifier.Kind()).WithTrailingTrivia(SyntaxFactory.Space));
                }
            }

            return argument;
        }).ToList();
        var separators = Enumerable.Repeat(SyntaxFactory.Token(SyntaxKind.CommaToken).WithTrailingTrivia(SyntaxFactory.Space), Math.Max(0, arguments.Count - 1));

        var invocation = SyntaxFactory.InvocationExpression(
            SyntaxFactory.ParseExpression(target + "." + entryPoint),
            SyntaxFactory.ArgumentList(SyntaxFactory.SeparatedList(arguments, separators)));

        SyntaxTriviaList leading = node.GetLeadingTrivia();
        string indent = leading.LastOrDefault(t => t.IsKind(SyntaxKind.WhitespaceTrivia)).ToString();
        SyntaxTriviaList marker = SyntaxFactory.TriviaList(
            SyntaxFactory.Comment("// WPF NT: managed replacement of a native entry point."),
            SyntaxFactory.EndOfLine("\n"),
            SyntaxFactory.Whitespace(indent));

        // Modifiers without 'extern' (its trivia, e.g. a /*HRESULT*/ comment, moves to the next token).
        var modifiers = new List<SyntaxToken>();
        SyntaxTriviaList carried = default;
        foreach (SyntaxToken modifier in node.Modifiers)
        {
            if (modifier.IsKind(SyntaxKind.ExternKeyword))
            {
                carried = modifier.TrailingTrivia;
                continue;
            }

            modifiers.Add(modifier);
        }

        TypeSyntax returnType = carried.Any(t => t.IsKind(SyntaxKind.MultiLineCommentTrivia))
            ? node.ReturnType.WithLeadingTrivia(carried.AddRange(node.ReturnType.GetLeadingTrivia()))
            : node.ReturnType;

        MethodDeclarationSyntax rewritten = node
            .WithAttributeLists(lists)
            .WithModifiers(SyntaxFactory.TokenList(modifiers))
            .WithReturnType(returnType)
            .WithParameterList(parameterList.WithCloseParenToken(parameterList.CloseParenToken.WithTrailingTrivia(SyntaxFactory.Space)))
            .WithExpressionBody(SyntaxFactory.ArrowExpressionClause(SyntaxFactory.Token(SyntaxKind.EqualsGreaterThanToken).WithTrailingTrivia(SyntaxFactory.Space), invocation))
            .WithSemicolonToken(node.SemicolonToken);

        // Mark the change for reviewers and upstream merges: the marker goes right before the declaration.
        SyntaxToken first = rewritten.GetFirstToken();
        rewritten = rewritten.ReplaceToken(first, first.WithLeadingTrivia(first.LeadingTrivia.AddRange(marker)));
        if (lists.Count == 0)
        {
            // The first token was the DllImport attribute's bracket: keep the original leading trivia (blank lines).
            SyntaxToken newFirst = rewritten.GetFirstToken();
            rewritten = rewritten.ReplaceToken(newFirst, newFirst.WithLeadingTrivia(leading.AddRange(marker)));
        }

        string containing = string.Join(".", node.Ancestors().OfType<TypeDeclarationSyntax>().Reverse().Select(t => t.Identifier.Text));
        Console.WriteLine($"{file}\t{containing}\t{node.Identifier.Text}\t{entryPoint}");
        Count++;
        return rewritten;
    }
}
