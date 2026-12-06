
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

class Program
{
    static int Main(string[] args)
    {
        Console.BackgroundColor=ConsoleColor.White;
        Console.ForegroundColor=ConsoleColor.Black;
        
        Console.Clear();

        

        if (args.Length != 2)
        {
            Console.WriteLine("Usage:");
            Console.WriteLine("Java2Wasm input.java output.wasm");
            return 1;
        }

        try
        {
            string source = File.ReadAllText(args[0]);

            Compiler compiler = new Compiler(source);
            byte[] wasm = compiler.Compile();

            File.WriteAllBytes(args[1], wasm);

            Console.WriteLine("Compilation successful.");
            Console.WriteLine("Input : " + args[0]);
            Console.WriteLine("Output: " + args[1]);
            Console.WriteLine("Size  : " + wasm.Length + " bytes");

            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine("Compiler error:");
            Console.WriteLine(ex.Message);
            return 1;
        }
    }
}

class Token
{
    public string Text;
    public int Line;

    public Token(string text, int line)
    {
        Text = text;
        Line = line;
    }
}

class Lexer
{
    private string source;
    private int pos;
    private int line;

    public Lexer(string text)
    {
        source = text;
        pos = 0;
        line = 1;
    }

    public List<Token> Scan()
    {
        List<Token> result = new List<Token>();

        while (pos < source.Length)
        {
            char c = source[pos];

            if (c == '\n')
            {
                line++;
                pos++;
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                pos++;
                continue;
            }

            if (c == '/' && pos + 1 < source.Length)
            {
                if (source[pos + 1] == '/')
                {
                    while (pos < source.Length && source[pos] != '\n')
                        pos++;

                    continue;
                }

                if (source[pos + 1] == '*')
                {
                    pos += 2;

                    while (pos + 1 < source.Length &&
                           !(source[pos] == '*' && source[pos + 1] == '/'))
                    {
                        if (source[pos] == '\n')
                            line++;

                        pos++;
                    }

                    pos += 2;
                    continue;
                }
            }

            if (char.IsLetter(c) || c == '_')
            {
                int start = pos;

                while (pos < source.Length &&
                       (char.IsLetterOrDigit(source[pos]) ||
                        source[pos] == '_'))
                    pos++;

                result.Add(new Token(source.Substring(start, pos - start), line));
                continue;
            }

            if (char.IsDigit(c))
            {
                int start = pos;

                while (pos < source.Length && char.IsDigit(source[pos]))
                    pos++;

                result.Add(new Token(source.Substring(start, pos - start), line));
                continue;
            }

            if (c == '"')
            {
                pos++;
                StringBuilder value = new StringBuilder();

                while (pos < source.Length && source[pos] != '"')
                {
                    if (source[pos] == '\\' && pos + 1 < source.Length)
                    {
                        pos++;
                        char escaped = source[pos];

                        switch (escaped)
                        {
                            case 'n': value.Append('\n'); break;
                            case 'r': value.Append('\r'); break;
                            case 't': value.Append('\t'); break;
                            case '"': value.Append('"'); break;
                            case '\\': value.Append('\\'); break;
                            default: value.Append(escaped); break;
                        }

                        pos++;
                        continue;
                    }

                    if (source[pos] == '\n')
                        line++;

                    value.Append(source[pos]);
                    pos++;
                }

                if (pos >= source.Length)
                    throw new Exception("Unterminated string at line " + line);

                pos++;

                result.Add(new Token("\"" + value.ToString() + "\"", line));
                continue;
            }

            string op = c.ToString();

            if (pos + 1 < source.Length)
            {
                string two = source.Substring(pos, 2);

                if (two == "==" || two == "!=" ||
                    two == "<=" || two == ">=" ||
                    two == "&&" || two == "||" ||
                    two == "++" || two == "--")
                {
                    op = two;
                    pos += 2;
                    result.Add(new Token(op, line));
                    continue;
                }
            }

            pos++;
            result.Add(new Token(op, line));
        }

        result.Add(new Token("<EOF>", line));
        return result;
    }
}

class Compiler
{
    private List<Token> tokens;
    private int position;

    private List<byte> code = new List<byte>();
    private List<byte[]> strings = new List<byte[]>();
    private List<int> stringOffsets = new List<int>();

    private Dictionary<string, int> variables =
        new Dictionary<string, int>();

    private int localCount;
    private int nextDataOffset = 2048;

    public Compiler(string source)
    {
        Lexer lexer = new Lexer(source);
        tokens = lexer.Scan();
    }

    private Token Current
    {
        get { return tokens[position]; }
    }

    private string Peek
    {
        get { return Current.Text; }
    }

    private Token Next()
    {
        Token t = Current;

        if (position < tokens.Count - 1)
            position++;

        return t;
    }

    private bool Match(string value)
    {
        if (Peek == value)
        {
            Next();
            return true;
        }

        return false;
    }

    private void Expect(string value)
    {
        if (!Match(value))
            Error("Expected '" + value + "'");
    }

    private void Error(string message)
    {
        throw new Exception(
            message + " at line " + Current.Line);
    }

    public byte[] Compile()
    {
        FindMain();

        while (Peek != "}" && Peek != "<EOF>")
            Statement();

        Expect("}");

        Emit(0x0B); // Function end

        return BuildModule();
    }

    private void FindMain()
    {
        bool found = false;

        while (Peek != "<EOF>")
        {
            if (Peek == "main")
            {
                Next();

                Expect("(");

                int depth = 1;

                while (depth > 0 && Peek != "<EOF>")
                {
                    if (Match("("))
                        depth++;
                    else if (Match(")"))
                        depth--;
                    else
                        Next();
                }

                if (Peek == "{")
                {
                    Next();
                    found = true;
                    break;
                }
            }
            else
            {
                Next();
            }
        }

        if (!found)
            Error("Java main method not found");
    }

    private void Statement()
    {
        if (Match(";"))
            return;

        if (Match("{"))
        {
            while (Peek != "}" && Peek != "<EOF>")
                Statement();

            Expect("}");
            return;
        }

        if (Match("int"))
        {
            DeclareVariable();
            return;
        }

        if (Match("if"))
        {
            IfStatement();
            return;
        }

        if (Match("while"))
        {
            WhileStatement();
            return;
        }

        if (Match("return"))
        {
            Match(";");
            Emit(0x0F); // return
            return;
        }

        if (Peek == "System")
        {
            PrintStatement();
            return;
        }

        if (Peek == "++" || Peek == "--")
            Error("Prefix increment/decrement is not supported");

        if (Peek == "}")
            return;

        if (position + 1 < tokens.Count &&
            tokens[position + 1].Text == "=")
        {
            Assignment();
            return;
        }

        if (position + 1 < tokens.Count &&
            (tokens[position + 1].Text == "++" ||
             tokens[position + 1].Text == "--"))
        {
            string name = Next().Text;
            string op = Next().Text;

            LoadVariable(name);
            EmitI32Const(1);
            Emit(op == "++" ? (byte)0x6A : (byte)0x6B);
            StoreVariable(name);

            Expect(";");
            return;
        }

        Error("Unsupported statement");
    }

    private void DeclareVariable()
    {
        string name = Next().Text;

        if (variables.ContainsKey(name))
            Error("Variable already declared: " + name);

        int index = localCount++;
        variables.Add(name, index);

        if (Match("="))
            Expression();
        else
            EmitI32Const(0);

        EmitLocal(0x21, index); // local.set

        Expect(";");
    }

    private void Assignment()
    {
        string name = Next().Text;
        Expect("=");

        Expression();
        StoreVariable(name);

        Expect(";");
    }

    private void StoreVariable(string name)
    {
        if (!variables.ContainsKey(name))
            Error("Unknown variable: " + name);

        EmitLocal(0x21, variables[name]);
    }

    private void LoadVariable(string name)
    {
        if (!variables.ContainsKey(name))
            Error("Unknown variable: " + name);

        EmitLocal(0x20, variables[name]);
    }

    private void IfStatement()
    {
        Expect("(");
        Expression();
        Expect(")");

        Emit(0x04); // if
        Emit(0x40); // void block type

        Statement();

        if (Match("else"))
        {
            Emit(0x05); // else
            Statement();
        }

        Emit(0x0B); // end
    }

    private void WhileStatement()
    {
        Expect("(");

        Emit(0x02); // block
        Emit(0x40);

        Emit(0x03); // loop
        Emit(0x40);

        Expression();
        Expect(")");

        Emit(0x45); // i32.eqz
        Emit(0x0D); // br_if
        Emit(0x01); // exit block

        Statement();

        Emit(0x0C); // br
        Emit(0x00); // repeat loop

        Emit(0x0B); // end loop
        Emit(0x0B); // end block
    }

    private void PrintStatement()
    {
        Expect("System");
        Expect(".");
        Expect("out");
        Expect(".");
        Expect("println");
        Expect("(");

        if (Peek.Length > 0 && Peek[0] == '"')
        {
            string text = Next().Text;
            text = text.Substring(1, text.Length - 2);

            AddPrint(text + "\n");
        }
        else
        {
            Error("println currently supports string literals only");
        }

        Expect(")");
        Expect(";");
    }

    private void AddPrint(string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);

        int offset = nextDataOffset;
        nextDataOffset += bytes.Length + 8;

        strings.Add(bytes);
        stringOffsets.Add(offset);

        // Write the WASI iovec structure into linear memory.

        EmitI32Const(1024);
        EmitI32Const(offset);
        Emit(0x36); // i32.store
        Emit(0x02); // alignment
        Emit(0x00); // offset

        EmitI32Const(1028);
        EmitI32Const(bytes.Length);
        Emit(0x36);
        Emit(0x02);
        Emit(0x00);

        // fd_write(1, 1024, 1, 1032)

        EmitI32Const(1);
        EmitI32Const(1024);
        EmitI32Const(1);
        EmitI32Const(1032);

        Emit(0x10); // call
        Emit(0x00); // imported fd_write

        Emit(0x1A); // drop return value
    }

    private void Expression()
    {
        Equality();
    }

    private void Equality()
    {
        Comparison();

        while (Peek == "==" || Peek == "!=")
        {
            string op = Next().Text;
            Comparison();

            Emit(op == "==" ? (byte)0x46 : (byte)0x47);
        }
    }

    private void Comparison()
    {
        Term();

        while (Peek == "<" || Peek == ">" ||
               Peek == "<=" || Peek == ">=")
        {
            string op = Next().Text;
            Term();

            switch (op)
            {
                case "<": Emit(0x48); break;
                case ">": Emit(0x4A); break;
                case "<=": Emit(0x4C); break;
                case ">=": Emit(0x4E); break;
            }
        }
    }

    private void Term()
    {
        Factor();

        while (Peek == "+" || Peek == "-")
        {
            string op = Next().Text;
            Factor();

            Emit(op == "+" ? (byte)0x6A : (byte)0x6B);
        }
    }

    private void Factor()
    {
        Unary();

        while (Peek == "*" || Peek == "/" || Peek == "%")
        {
            string op = Next().Text;
            Unary();

            switch (op)
            {
                case "*": Emit(0x6C); break;
                case "/": Emit(0x6D); break;
                case "%": Emit(0x6F); break;
            }
        }
    }

    private void Unary()
    {
        if (Match("-"))
        {
            EmitI32Const(0);
            Unary();
            Emit(0x6B);
            return;
        }

        if (Match("!"))
        {
            Unary();
            Emit(0x45); // i32.eqz
            return;
        }

        Primary();
    }

    private void Primary()
    {
        if (Match("("))
        {
            Expression();
            Expect(")");
            return;
        }

        if (Peek.Length > 0 && char.IsDigit(Peek[0]))
        {
            int value;

            if (!int.TryParse(Next().Text, out value))
                Error("Invalid integer");

            EmitI32Const(value);
            return;
        }

        if (Peek == "true")
        {
            Next();
            EmitI32Const(1);
            return;
        }

        if (Peek == "false")
        {
            Next();
            EmitI32Const(0);
            return;
        }

        if (Peek.Length > 0 &&
            (char.IsLetter(Peek[0]) || Peek[0] == '_'))
        {
            string name = Next().Text;
            LoadVariable(name);
            return;
        }

        Error("Invalid expression");
    }

    private void Emit(byte value)
    {
        code.Add(value);
    }

    private void EmitI32Const(int value)
    {
        Emit(0x41);
        WriteSignedLeb(code, value);
    }

    private void EmitLocal(byte opcode, int index)
    {
        Emit(opcode);
        WriteUnsignedLeb(code,(uint) index);
    }

    private static void WriteUnsignedLeb(List<byte> output, uint value)
    {
        do
        {
            byte b = (byte)(value & 0x7F);
            value >>= 7;

            if (value != 0)
                b |= 0x80;

            output.Add(b);
        }
        while (value != 0);
    }

    private static void WriteSignedLeb(List<byte> output, int value)
    {
        bool more = true;

        while (more)
        {
            byte b = (byte)(value & 0x7F);
            value >>= 7;

            bool sign = (b & 0x40) != 0;

            if ((value == 0 && !sign) ||
                (value == -1 && sign))
                more = false;
            else
                b |= 0x80;

            output.Add(b);
        }
    }

    private static void WriteName(List<byte> output, string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);

        WriteUnsignedLeb(output, (uint)bytes.Length);
        output.AddRange(bytes);
    }

    private static void AddSection(
        List<byte> module,
        byte id,
        List<byte> content)
    {
        module.Add(id);
        WriteUnsignedLeb(module, (uint)content.Count);
        module.AddRange(content);
    }

    private byte[] BuildModule()
    {
        List<byte> module = new List<byte>();

        // WebAssembly magic and version.

        module.AddRange(new byte[]
        {
            0x00, 0x61, 0x73, 0x6D,
            0x01, 0x00, 0x00, 0x00
        });

        // TYPE SECTION

        List<byte> types = new List<byte>();

        WriteUnsignedLeb(types, 2);

        // Type 0: fd_write(i32, i32, i32, i32) -> i32

        types.Add(0x60);
        WriteUnsignedLeb(types, 4);

        types.Add(0x7F);
        types.Add(0x7F);
        types.Add(0x7F);
        types.Add(0x7F);

        WriteUnsignedLeb(types, 1);
        types.Add(0x7F);

        // Type 1: main() -> void

        types.Add(0x60);
        WriteUnsignedLeb(types, 0);
        WriteUnsignedLeb(types, 0);

        AddSection(module, 1, types);

        // IMPORT SECTION

        List<byte> imports = new List<byte>();

        WriteUnsignedLeb(imports, 1);

        WriteName(imports, "wasi_snapshot_preview1");
        WriteName(imports, "fd_write");

        imports.Add(0x00); // Function import
        WriteUnsignedLeb(imports, 0);

        AddSection(module, 2, imports);

        // FUNCTION SECTION

        List<byte> functions = new List<byte>();

        WriteUnsignedLeb(functions, 1);
        WriteUnsignedLeb(functions, 1);

        AddSection(module, 3, functions);

        // MEMORY SECTION

        List<byte> memory = new List<byte>();

        WriteUnsignedLeb(memory, 1);
        memory.Add(0x00);
        WriteUnsignedLeb(memory, 1);

        AddSection(module, 5, memory);

        // EXPORT SECTION

        List<byte> exports = new List<byte>();

        WriteUnsignedLeb(exports, 2);

        WriteName(exports, "_start");
        exports.Add(0x00);
        WriteUnsignedLeb(exports, 1);

        WriteName(exports, "memory");
        exports.Add(0x02);
        WriteUnsignedLeb(exports, 0);

        AddSection(module, 7, exports);

        // CODE SECTION

        List<byte> body = new List<byte>();

        // Local variable declarations.

        if (localCount == 0)
        {
            WriteUnsignedLeb(body, 0);
        }
        else
        {
            WriteUnsignedLeb(body, 1);
            WriteUnsignedLeb(body, (uint)localCount);
            body.Add(0x7F); // i32
        }

        body.AddRange(code);

        List<byte> functionsCode = new List<byte>();

        WriteUnsignedLeb(functionsCode, 1);
        WriteUnsignedLeb(functionsCode, (uint)body.Count);
        functionsCode.AddRange(body);

        AddSection(module, 10, functionsCode);

        // DATA SECTION

        List<byte> data = new List<byte>();

        WriteUnsignedLeb(data, (uint)strings.Count);

        for (int i = 0; i < strings.Count; i++)
        {
            data.Add(0x00); // Active data segment

            data.Add(0x41); // i32.const
            WriteSignedLeb(data, stringOffsets[i]);
            data.Add(0x0B); // end

            WriteUnsignedLeb(data, (uint)strings[i].Length);
            data.AddRange(strings[i]);
        }

        if (strings.Count > 0)
            AddSection(module, 11, data);

        return module.ToArray();
    }
}
