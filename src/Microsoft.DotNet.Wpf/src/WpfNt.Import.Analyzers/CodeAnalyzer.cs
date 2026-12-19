// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace WpfNt.Import.Analyzers;

/// <summary>The C# differences (syntax: bindings and sliders created in code).</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class CodeAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(
        Rules.CodeTextBindingTrigger, Rules.CodeSliderMaximum, Rules.CodeContentStringFormat);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(AnalyzeInvocation, SyntaxKind.InvocationExpression);
        context.RegisterSyntaxNodeAction(AnalyzeCreation, SyntaxKind.ObjectCreationExpression);
    }

    // x.SetBinding(TextBox.TextProperty, new Binding(...) { ... }) / (ContentControl.ContentProperty, ... StringFormat).
    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
    {
        var call = (InvocationExpressionSyntax)context.Node;
        string method = call.Expression switch
        {
            MemberAccessExpressionSyntax m => m.Name.Identifier.Text,
            IdentifierNameSyntax i => i.Identifier.Text,
            _ => string.Empty,
        };
        if (method != "SetBinding" || call.ArgumentList.Arguments.Count < 2)
        {
            return;
        }

        string property = call.ArgumentList.Arguments[0].Expression.ToString();
        ExpressionSyntax binding = call.ArgumentList.Arguments[1].Expression;
        string bindingText = BindingText(call, binding);
        if (property.EndsWith("TextBox.TextProperty", System.StringComparison.Ordinal) && bindingText.IndexOf("UpdateSourceTrigger", System.StringComparison.Ordinal) < 0
            && bindingText.IndexOf("BindingMode.OneWay", System.StringComparison.Ordinal) < 0)
        {
            context.ReportDiagnostic(Diagnostic.Create(Rules.CodeTextBindingTrigger, call.GetLocation()));
        }

        if (property.EndsWith(".ContentProperty", System.StringComparison.Ordinal) && bindingText.IndexOf("StringFormat", System.StringComparison.Ordinal) >= 0)
        {
            context.ReportDiagnostic(Diagnostic.Create(Rules.CodeContentStringFormat, call.GetLocation()));
        }
    }

    // The binding's text: the expression, or the initializer of a local it names (and assignments to its members).
    private static string BindingText(SyntaxNode call, ExpressionSyntax binding)
    {
        if (binding is not IdentifierNameSyntax id)
        {
            return binding.ToString();
        }

        SyntaxNode? body = call.Ancestors().FirstOrDefault(a => a is BlockSyntax);
        if (body is null)
        {
            return binding.ToString();
        }

        string name = id.Identifier.Text;
        var parts = body.DescendantNodes().OfType<VariableDeclaratorSyntax>().Where(v => v.Identifier.Text == name).Select(v => v.Initializer?.ToString() ?? string.Empty)
            .Concat(body.DescendantNodes().OfType<AssignmentExpressionSyntax>().Where(a => a.Left is MemberAccessExpressionSyntax m && m.Expression.ToString() == name).Select(a => a.ToString()));
        return string.Join(" ", parts);
    }

    // new Slider { Value = 50 } without Maximum.
    private static void AnalyzeCreation(SyntaxNodeAnalysisContext context)
    {
        var creation = (ObjectCreationExpressionSyntax)context.Node;
        string type = creation.Type.ToString();
        if (type != "Slider" && !type.EndsWith(".Slider", System.StringComparison.Ordinal))
        {
            return;
        }

        bool hasMaximum = creation.Initializer?.Expressions.OfType<AssignmentExpressionSyntax>().Any(a => a.Left.ToString() == "Maximum") == true;
        if (hasMaximum)
        {
            return;
        }

        // Set later on the variable it is assigned to?
        string? variable = (creation.Parent as EqualsValueClauseSyntax)?.Parent is VariableDeclaratorSyntax v ? v.Identifier.Text : null;
        SyntaxNode? body = creation.Ancestors().FirstOrDefault(a => a is BlockSyntax);
        if (variable is not null && body is not null && body.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a => a.Left.ToString() == variable + ".Maximum"))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(Rules.CodeSliderMaximum, creation.GetLocation()));
    }
}
