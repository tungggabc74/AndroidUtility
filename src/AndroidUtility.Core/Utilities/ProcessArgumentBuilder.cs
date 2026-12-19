using System;
using System.Collections.Generic;
using System.Text;

namespace AndroidUtility.Core.Utilities
{
    public static class ProcessArgumentBuilder
    {
        /// <summary>
        /// Quotes a single argument according to Windows CreateProcess / CommandLineToArgvW rules.
        /// Never uses cmd.exe escaping.
        /// </summary>
        public static string QuoteArgument(string arg)
        {
            if (arg == null)
            {
                return "\"\"";
            }

            if (arg.Length == 0)
            {
                return "\"\"";
            }

            var needsQuotes = false;
            for (var i = 0; i < arg.Length; i++)
            {
                var c = arg[i];
                if (char.IsWhiteSpace(c) || c == '"')
                {
                    needsQuotes = true;
                    break;
                }
            }

            if (!needsQuotes)
            {
                return arg;
            }

            var sb = new StringBuilder();
            sb.Append('"');

            var backslashCount = 0;
            for (var i = 0; i < arg.Length; i++)
            {
                var c = arg[i];
                if (c == '\\')
                {
                    backslashCount++;
                }
                else if (c == '"')
                {
                    sb.Append('\\', backslashCount * 2 + 1);
                    sb.Append('"');
                    backslashCount = 0;
                }
                else
                {
                    if (backslashCount > 0)
                    {
                        sb.Append('\\', backslashCount);
                        backslashCount = 0;
                    }
                    sb.Append(c);
                }
            }

            if (backslashCount > 0)
            {
                sb.Append('\\', backslashCount * 2);
            }

            sb.Append('"');
            return sb.ToString();
        }

        public static string Build(IEnumerable<string> arguments)
        {
            if (arguments == null)
            {
                return string.Empty;
            }

            var sb = new StringBuilder();
            var first = true;
            foreach (var arg in arguments)
            {
                if (!first)
                {
                    sb.Append(' ');
                }
                sb.Append(QuoteArgument(arg));
                first = false;
            }

            return sb.ToString();
        }

        /// <summary>
        /// Tokenizes a user-entered command line into arguments supporting double quotes, single quotes,
        /// and backslash-escaped quotes without invoking a shell interpreter.
        /// </summary>
        public static bool TryTokenize(string commandLine, out List<string> tokens, out string error)
        {
            tokens = new List<string>();
            error = string.Empty;

            if (string.IsNullOrWhiteSpace(commandLine))
            {
                return true;
            }

            var current = new StringBuilder();
            var inDoubleQuotes = false;
            var inSingleQuotes = false;
            var hasToken = false;

            for (var i = 0; i < commandLine.Length; i++)
            {
                var c = commandLine[i];

                if (c == '\\' && i + 1 < commandLine.Length && commandLine[i + 1] == '"' && !inSingleQuotes)
                {
                    current.Append('"');
                    hasToken = true;
                    i++;
                    continue;
                }

                if (c == '"' && !inSingleQuotes)
                {
                    inDoubleQuotes = !inDoubleQuotes;
                    hasToken = true;
                    continue;
                }

                if (c == '\'' && !inDoubleQuotes)
                {
                    inSingleQuotes = !inSingleQuotes;
                    hasToken = true;
                    continue;
                }

                if (char.IsWhiteSpace(c) && !inDoubleQuotes && !inSingleQuotes)
                {
                    if (hasToken)
                    {
                        tokens.Add(current.ToString());
                        current.Clear();
                        hasToken = false;
                    }
                    continue;
                }

                current.Append(c);
                hasToken = true;
            }

            if (inDoubleQuotes || inSingleQuotes)
            {
                error = "Unterminated quote in command line.";
                tokens.Clear();
                return false;
            }

            if (hasToken)
            {
                tokens.Add(current.ToString());
            }

            return true;
        }
    }
}
