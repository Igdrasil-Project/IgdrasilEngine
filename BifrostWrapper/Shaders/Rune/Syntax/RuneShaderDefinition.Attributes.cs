using System.Text.RegularExpressions;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

namespace IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;

public partial class RuneShaderDefinition
{
    // Generic literal grammar only. The shared registry, not the parser, owns attribute semantics.
    private static string ParsePropertyAttributes(string text,int line,int column,ICollection<ShaderPropertyAttribute> attributes)
    {
        var cursor=0;
        void White() { while(cursor<text.Length && char.IsWhiteSpace(text[cursor])) cursor++; }
        void Expect(char expected) { White(); if(cursor>=text.Length || text[cursor++]!=expected) throw new RuneSyntaxException($"Expected '{expected}' in property attribute.",line,null,column+Math.Max(0,cursor-1),1); }
        while(true)
        {
            White();
            if(cursor>=text.Length || text[cursor]!='[') return text[cursor..];
            var start=cursor++;
            White();
            var name=Regex.Match(text[cursor..],@"^[A-Za-z_][A-Za-z0-9_]*");
            if(!name.Success) throw new RuneSyntaxException("Expected attribute name.",line,null,column+cursor,1);
            cursor+=name.Length;
            var arguments=new List<ShaderAttributeArgument>();
            White();
            if(cursor<text.Length && text[cursor]=='(')
            {
                cursor++; White();
                if(cursor<text.Length && text[cursor]!=')')
                    while(true)
                    {
                        White();
                        var literal=Regex.Match(text[cursor..],"^(?:\"(?:[^\"\\\\]|\\\\.)*\"|true\\b|false\\b|[+-]?(?:[0-9]+(?:\\.[0-9]*)?|\\.[0-9]+)(?:[eE][+-]?[0-9]+)?)");
                        if(!literal.Success) throw new RuneSyntaxException("Expected numeric, string or boolean attribute literal.",line,null,column+cursor,1);
                        arguments.Add(new(literal.Value,line,column+cursor)); cursor+=literal.Length; White();
                        if(cursor<text.Length && text[cursor]=='=')
                        {
                            if(name.Value!="Enum" || arguments[^1].Value is not string)
                                throw new RuneSyntaxException("Only Enum string labels can have an assigned value.",line,null,column+cursor,1);
                            cursor++; White();
                            var value=Regex.Match(text[cursor..],@"^[+-]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?");
                            if(!value.Success) throw new RuneSyntaxException("Expected a numeric Enum value after '='.",line,null,column+cursor,1);
                            arguments.Add(new(value.Value,line,column+cursor)); cursor+=value.Length; White();
                        }
                        if(cursor>=text.Length || text[cursor]!=',') break;
                        cursor++;
                    }
                Expect(')');
            }
            Expect(']');
            attributes.Add(new(name.Value,arguments,line,column+start,cursor-start));
        }
    }
}
