using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace AsanPcNetConfig.Core
{
    public sealed class CsvStreamReader : IDisposable
    {
        private readonly TextReader _reader;
        private readonly bool _leaveOpen;
        private readonly StringBuilder _cellBuilder;
        private int _lineNumber;
        private bool _eof;

        public int CurrentRowStartLine { get; private set; }

        public CsvStreamReader(Stream stream, Encoding encoding, bool detectEncodingFromByteOrderMarks, bool leaveOpen)
        {
            if (stream == null)
            {
                throw new ArgumentNullException("stream");
            }

            Encoding effectiveEncoding = encoding ?? new UTF8Encoding(false, true);
            _reader = new StreamReader(stream, effectiveEncoding, detectEncodingFromByteOrderMarks, 16384, leaveOpen);
            _leaveOpen = leaveOpen;
            _cellBuilder = new StringBuilder(128);
            _lineNumber = 1;
            CurrentRowStartLine = 1;
        }

        public CsvStreamReader(TextReader reader)
        {
            if (reader == null)
            {
                throw new ArgumentNullException("reader");
            }

            _reader = reader;
            _leaveOpen = false;
            _cellBuilder = new StringBuilder(128);
            _lineNumber = 1;
            CurrentRowStartLine = 1;
        }

        public string[] ReadRow()
        {
            if (_eof)
            {
                return null;
            }

            int peek = _reader.Peek();
            while (peek == '\r' || peek == '\n')
            {
                ConsumeNewLine();
                peek = _reader.Peek();
            }

            if (peek < 0)
            {
                _eof = true;
                return null;
            }

            CurrentRowStartLine = _lineNumber;
            List<string> fields = new List<string>(16);

            while (true)
            {
                _cellBuilder.Clear();
                int next = _reader.Peek();

                // Skip leading spaces before an opening quote if unquoted whitespace precedes a quote?
                // Keep RFC 4180 strict: only treat field as quoted when first char of field is '"'.
                if (next == '"')
                {
                    int quoteStartLine = _lineNumber;
                    _reader.Read(); // consume opening quote
                    bool closedQuote = false;

                    while (true)
                    {
                        int ch = _reader.Read();
                        if (ch < 0)
                        {
                            throw new FormatException(
                                String.Format("CSV {0}행의 인용부호 형식이 올바르지 않습니다.", quoteStartLine));
                        }

                        if (ch == '"')
                        {
                            if (_reader.Peek() == '"')
                            {
                                _reader.Read();
                                _cellBuilder.Append('"');
                            }
                            else
                            {
                                closedQuote = true;
                                break;
                            }
                        }
                        else if (ch == '\r')
                        {
                            if (_reader.Peek() == '\n')
                            {
                                _reader.Read();
                                _cellBuilder.Append("\r\n");
                            }
                            else
                            {
                                _cellBuilder.Append('\r');
                            }

                            _lineNumber++;
                        }
                        else if (ch == '\n')
                        {
                            _cellBuilder.Append('\n');
                            _lineNumber++;
                        }
                        else
                        {
                            _cellBuilder.Append((char)ch);
                        }
                    }

                    if (!closedQuote)
                    {
                        throw new FormatException(
                            String.Format("CSV {0}행의 인용부호 형식이 올바르지 않습니다.", quoteStartLine));
                    }

                    // After closing quote, allow optional whitespace before delimiter or newline
                    while (true)
                    {
                        int after = _reader.Peek();
                        if (after == ' ' || after == '\t')
                        {
                            _reader.Read();
                            continue;
                        }

                        break;
                    }

                    fields.Add(_cellBuilder.ToString());

                    int sep = _reader.Peek();
                    if (sep == ',')
                    {
                        _reader.Read();
                        continue;
                    }

                    if (sep == '\r' || sep == '\n')
                    {
                        ConsumeNewLine();
                        return fields.ToArray();
                    }

                    if (sep < 0)
                    {
                        _eof = true;
                        return fields.ToArray();
                    }

                    throw new FormatException(
                        String.Format("CSV {0}행의 닫는 인용부호 뒤에 잘못된 문자가 있습니다.", quoteStartLine));
                }
                else
                {
                    while (true)
                    {
                        int ch = _reader.Peek();
                        if (ch < 0)
                        {
                            fields.Add(_cellBuilder.ToString());
                            _eof = true;
                            return fields.ToArray();
                        }

                        if (ch == ',')
                        {
                            _reader.Read();
                            fields.Add(_cellBuilder.ToString());
                            break;
                        }

                        if (ch == '\r' || ch == '\n')
                        {
                            fields.Add(_cellBuilder.ToString());
                            ConsumeNewLine();
                            return fields.ToArray();
                        }

                        _reader.Read();
                        if (_cellBuilder.Length == 0 && ch == 0xFEFF)
                        {
                            continue;
                        }

                        _cellBuilder.Append((char)ch);
                    }
                }
            }
        }

        private void ConsumeNewLine()
        {
            int ch = _reader.Read();
            if (ch == '\r' && _reader.Peek() == '\n')
            {
                _reader.Read();
            }

            _lineNumber++;
        }

        public void Dispose()
        {
            if (!_leaveOpen)
            {
                _reader.Dispose();
            }
        }
    }
}
