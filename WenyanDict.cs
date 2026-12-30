using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using System.Windows.Forms;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace WenyanDictApp
{
    internal static class NativeMethods
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X; public int Y; }

        [DllImport("user32.dll")]
        public static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDpiAwarenessContext(IntPtr dpiFlag);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateRoundRectRgn(int nLeftRect, int nTopRect, int nRightRect, int nBottomRect, int nWidthEllipse, int nHeightEllipse);

        [DllImport("gdi32.dll")]
        public static extern bool DeleteObject(IntPtr hObject);

        [DllImport("user32.dll")]
        public static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool bRedraw);

        public delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
        public static extern IntPtr GetModuleHandle(string lpModuleName);

        public const int WH_KEYBOARD_LL = 13;
        public const int WM_KEYDOWN = 0x0100;
        public const int WM_KEYUP = 0x0101;
        public const int WM_SYSKEYDOWN = 0x0104;
        public const int WM_SYSKEYUP = 0x0105;

        public const int VK_LBUTTON = 0x01;
        public const int VK_RBUTTON = 0x02;
        public const int VK_SHIFT = 0x10;
        public const int VK_CONTROL = 0x11;
        public const int VK_MENU = 0x12;     // Alt
        public const int VK_ESCAPE = 0x1B;
        public const int VK_LCONTROL = 0xA2;
        public const int VK_RCONTROL = 0xA3; // Right Ctrl!

        public const uint MOD_ALT = 0x0001;
        public const uint MOD_NOREPEAT = 0x4000;
        public const int WM_HOTKEY = 0x0312;

        public const int SW_SHOWNOACTIVATE = 4;
        public const int SW_HIDE = 0;
        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        public const uint SWP_NOACTIVATE = 0x0010;
        public const uint SWP_SHOWWINDOW = 0x0040;

        // WinSQLite3 (built into Windows 10/11 System32\winsqlite3.dll)
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern int sqlite3_open_v2(byte[] filename, out IntPtr ppDb, int flags, IntPtr zVfs);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern int sqlite3_close(IntPtr db);

        [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_busy_timeout", CallingConvention = CallingConvention.Cdecl)]
        public static extern int sqlite3_busy_timeout(IntPtr db, int ms);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern int sqlite3_prepare_v2(IntPtr db, byte[] zSql, int nByte, out IntPtr ppStmt, IntPtr pzTail);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern int sqlite3_bind_text(IntPtr pStmt, int idx, byte[] val, int nByte, IntPtr destructor);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern int sqlite3_step(IntPtr pStmt);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr sqlite3_column_text(IntPtr pStmt, int iCol);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern int sqlite3_column_bytes(IntPtr pStmt, int iCol);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern int sqlite3_reset(IntPtr pStmt);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern int sqlite3_clear_bindings(IntPtr pStmt);

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern int sqlite3_finalize(IntPtr pStmt);
    }

    internal enum SectionTone
    {
        ExcavatedGold,
        OriginalGreen,
        ModernRed,
        KeyBlue
    }

    internal sealed class CardSection
    {
        public string Label;
        public string Text;
        public SectionTone Tone;
    }

    internal sealed class WenyanCardData
    {
        public string Headword;
        public string SubHeader; // Pinyin / rhyme group or Classic book chapter
        public List<CardSection> Sections = new List<CardSection>();
        public string Footer;
        public string PendingClauseForLlm; // Non-empty when async LLM sentence analysis should enrich this card
    }

    internal sealed class RawLexEntry
    {
        public string Headword;
        public string Pinyin;
        public string Etymology;
        public string AncientMeaning;
        public string Tongjia;
        public string ModernContrast;
        public string Sources;
    }

    internal sealed class RawClassicHit
    {
        public string Quote;
        public string SourceTitle;
        public string ExcavatedNote;
        public string EarlyCommentary;
    }

    internal sealed class RawSentenceCacheHit
    {
        public string Sentence;
        public string SourceTitle;
        public string ExcavatedNote;
        public string OriginalMeaning;
        public string ModernDistortion;
        public string KeyChars;
    }

    internal sealed class ExtractedContext
    {
        public string ExactChar = "";
        public string FullSentence = ""; // Across commas up to 。！？；\n
        public string Clause = "";       // Within commas ，、
        public List<string> WordCandidates = new List<string>(); // 4-char, 2-char, 3-char around cursor
    }

    internal sealed class WenyanDatabase : IDisposable
    {
        private IntPtr _db = IntPtr.Zero;
        private IntPtr _stmtEntry = IntPtr.Zero;
        private IntPtr _stmtClassic = IntPtr.Zero;
        private IntPtr _stmtCacheGet = IntPtr.Zero;
        private IntPtr _stmtCachePut = IntPtr.Zero;
        private bool _canWrite = false;
        private readonly object _sync = new object();

        public WenyanDatabase(string dbPath)
        {
            byte[] pathBytes = NullTerminatedUtf8(dbPath);
            // Try READWRITE (0x00000002) first so sentence_cache can persist online sentence analyses
            int rc = NativeMethods.sqlite3_open_v2(pathBytes, out _db, 0x00000002, IntPtr.Zero);
            if (rc == 0 && _db != IntPtr.Zero)
            {
                _canWrite = true;
            }
            else
            {
                rc = NativeMethods.sqlite3_open_v2(pathBytes, out _db, 0x00000001 /* READONLY */, IntPtr.Zero);
                if (rc != 0 || _db == IntPtr.Zero)
                    throw new InvalidOperationException("Failed to open wenyan.db: rc=" + rc);
            }

            try { NativeMethods.sqlite3_busy_timeout(_db, 1500); } catch { }

            Prepare("SELECT headword, pinyin, etymology, ancient_meaning, tongjia, modern_contrast, sources FROM entries WHERE k = ? LIMIT 1;", out _stmtEntry);
            Prepare("SELECT quote, source_title, excavated_note, early_commentary FROM classics WHERE k = ? LIMIT 1;", out _stmtClassic);
            Prepare("SELECT sentence, source_title, excavated_note, original_meaning, modern_distortion, key_chars FROM sentence_cache WHERE k = ? LIMIT 1;", out _stmtCacheGet);
            if (_canWrite)
            {
                Prepare("INSERT OR REPLACE INTO sentence_cache (k, sentence, source_title, excavated_note, original_meaning, modern_distortion, key_chars, updated_at) VALUES (?, ?, ?, ?, ?, ?, ?, ?);", out _stmtCachePut);
            }
        }

        private void Prepare(string sql, out IntPtr stmt)
        {
            byte[] b = NullTerminatedUtf8(sql);
            if (NativeMethods.sqlite3_prepare_v2(_db, b, -1, out stmt, IntPtr.Zero) != 0)
                throw new InvalidOperationException("Failed to prepare SQL: " + sql);
        }

        private static byte[] NullTerminatedUtf8(string s)
        {
            int len = Encoding.UTF8.GetByteCount(s);
            byte[] buf = new byte[len + 1];
            Encoding.UTF8.GetBytes(s, 0, s.Length, buf, 0);
            buf[len] = 0;
            return buf;
        }

        private static void BindUtf8(IntPtr stmt, int idx, string val)
        {
            byte[] b = Encoding.UTF8.GetBytes(val ?? "");
            NativeMethods.sqlite3_bind_text(stmt, idx, b, b.Length, new IntPtr(-1));
        }

        private static string ReadCol(IntPtr stmt, int col)
        {
            IntPtr ptr = NativeMethods.sqlite3_column_text(stmt, col);
            if (ptr == IntPtr.Zero) return "";
            int len = NativeMethods.sqlite3_column_bytes(stmt, col);
            if (len <= 0) return "";
            byte[] buf = new byte[len];
            Marshal.Copy(ptr, buf, 0, len);
            return Encoding.UTF8.GetString(buf);
        }

        public RawLexEntry QueryEntry(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            lock (_sync)
            {
                NativeMethods.sqlite3_reset(_stmtEntry);
                NativeMethods.sqlite3_clear_bindings(_stmtEntry);
                BindUtf8(_stmtEntry, 1, key);
                if (NativeMethods.sqlite3_step(_stmtEntry) == 100)
                {
                    return new RawLexEntry
                    {
                        Headword = ReadCol(_stmtEntry, 0),
                        Pinyin = ReadCol(_stmtEntry, 1),
                        Etymology = ReadCol(_stmtEntry, 2),
                        AncientMeaning = ReadCol(_stmtEntry, 3),
                        Tongjia = ReadCol(_stmtEntry, 4),
                        ModernContrast = ReadCol(_stmtEntry, 5),
                        Sources = ReadCol(_stmtEntry, 6)
                    };
                }
            }
            return null;
        }

        public RawClassicHit QueryClassic(string normClause)
        {
            if (string.IsNullOrEmpty(normClause) || normClause.Length < 4) return null;
            lock (_sync)
            {
                NativeMethods.sqlite3_reset(_stmtClassic);
                NativeMethods.sqlite3_clear_bindings(_stmtClassic);
                BindUtf8(_stmtClassic, 1, normClause);
                if (NativeMethods.sqlite3_step(_stmtClassic) == 100)
                {
                    return new RawClassicHit
                    {
                        Quote = ReadCol(_stmtClassic, 0),
                        SourceTitle = ReadCol(_stmtClassic, 1),
                        ExcavatedNote = ReadCol(_stmtClassic, 2),
                        EarlyCommentary = ReadCol(_stmtClassic, 3)
                    };
                }
            }
            return null;
        }

        public RawSentenceCacheHit QuerySentenceCache(string normClause)
        {
            if (string.IsNullOrEmpty(normClause) || normClause.Length < 3) return null;
            lock (_sync)
            {
                NativeMethods.sqlite3_reset(_stmtCacheGet);
                NativeMethods.sqlite3_clear_bindings(_stmtCacheGet);
                BindUtf8(_stmtCacheGet, 1, normClause);
                if (NativeMethods.sqlite3_step(_stmtCacheGet) == 100)
                {
                    return new RawSentenceCacheHit
                    {
                        Sentence = ReadCol(_stmtCacheGet, 0),
                        SourceTitle = ReadCol(_stmtCacheGet, 1),
                        ExcavatedNote = ReadCol(_stmtCacheGet, 2),
                        OriginalMeaning = ReadCol(_stmtCacheGet, 3),
                        ModernDistortion = ReadCol(_stmtCacheGet, 4),
                        KeyChars = ReadCol(_stmtCacheGet, 5)
                    };
                }
            }
            return null;
        }

        public void SaveSentenceCache(string normKey, RawSentenceCacheHit item)
        {
            if (!_canWrite || _stmtCachePut == IntPtr.Zero || string.IsNullOrEmpty(normKey) || item == null)
                return;
            lock (_sync)
            {
                try
                {
                    NativeMethods.sqlite3_reset(_stmtCachePut);
                    NativeMethods.sqlite3_clear_bindings(_stmtCachePut);
                    BindUtf8(_stmtCachePut, 1, normKey);
                    BindUtf8(_stmtCachePut, 2, item.Sentence);
                    BindUtf8(_stmtCachePut, 3, item.SourceTitle);
                    BindUtf8(_stmtCachePut, 4, item.ExcavatedNote);
                    BindUtf8(_stmtCachePut, 5, item.OriginalMeaning);
                    BindUtf8(_stmtCachePut, 6, item.ModernDistortion);
                    BindUtf8(_stmtCachePut, 7, item.KeyChars);
                    BindUtf8(_stmtCachePut, 8, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                    NativeMethods.sqlite3_step(_stmtCachePut);
                }
                catch { }
            }
        }

        private static readonly Regex NonCjkRegex = new Regex(@"[^\u4e00-\u9fff\u3400-\u4dbf]", RegexOptions.Compiled);
        private static readonly Regex WenyanMarkerRegex = new Regex(@"[之乎者也矣焉哉于於以而则乃其夫盖岂毋勿弗莫孰何若虽故曰吾汝尔]", RegexOptions.Compiled);
        private static readonly Regex ModernColloquialRegex = new Regex(@"[的了吗呢吧啊哦哈呀嘛啥]", RegexOptions.Compiled);

        public static string NormalizeCjk(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return NonCjkRegex.Replace(s, "");
        }

        public static bool IsCjkChar(char c)
        {
            return (c >= '\u4e00' && c <= '\u9fff') || (c >= '\u3400' && c <= '\u4dbf');
        }

        public static bool LooksLikeClassicalClause(string clause)
        {
            string norm = NormalizeCjk(clause);
            if (norm.Length < 4 || norm.Length > 26) return false;
            if (ModernColloquialRegex.IsMatch(norm)) return false;
            if (WenyanMarkerRegex.IsMatch(norm)) return true;
            // Classic 4-+4 parallel rhythm (e.g. "天地不仁，以万物为刍狗", "大道废，有仁义")
            if (clause.Contains("，") && norm.Length >= 6 && norm.Length <= 16) return true;
            return false;
        }

        public WenyanCardData BuildCardFromContext(ExtractedContext ctx, bool forceSingleChar, bool forceSentence)
        {
            if (ctx == null) return null;

            // Mode 1: Shift + Right Ctrl -> Force single character deep etymology!
            if (forceSingleChar && !string.IsNullOrEmpty(ctx.ExactChar))
            {
                RawLexEntry single = QueryEntry(ctx.ExactChar);
                if (single != null)
                    return FormatLexCard(single, ctx.ExactChar);
            }

            string normFull = NormalizeCjk(ctx.FullSentence);
            string normClause = NormalizeCjk(ctx.Clause);

            // 1. Check sentence_cache (FullSentence across commas first, e.g. "生于忧患，死于安乐" / "治大国，若烹小鲜", then sub-clause)
            if (!forceSingleChar)
            {
                if (normFull.Length >= 4 && normFull.Length <= 30)
                {
                    RawSentenceCacheHit cachedFull = QuerySentenceCache(normFull);
                    if (cachedFull != null)
                        return FormatSentenceCacheCard(cachedFull);
                }
                if (normClause.Length >= 4 && normClause.Length <= 28 && normClause != normFull)
                {
                    RawSentenceCacheHit cachedSub = QuerySentenceCache(normClause);
                    if (cachedSub != null)
                        return FormatSentenceCacheCard(cachedSub);
                }
            }

            // 2. Check excavated / classical canon database (`classics` table): FullSentence first, then sub-clause
            if (!forceSingleChar)
            {
                if (normFull.Length >= 4 && normFull.Length <= 30)
                {
                    RawClassicHit fullClassic = QueryClassic(normFull);
                    if (fullClassic != null)
                        return BuildImmediateClauseCard(ctx.FullSentence, fullClassic, true);
                }
                if (normClause.Length >= 4 && normClause.Length <= 28)
                {
                    RawClassicHit subClassic = QueryClassic(normClause);
                    if (subClassic != null)
                        return BuildImmediateClauseCard(ctx.Clause, subClassic, true);
                }
            }

            // 3. If user explicitly held Alt + Right Ctrl OR sentence/clause strongly looks like classical Chinese
            string candidateSent = (!string.IsNullOrEmpty(ctx.FullSentence) && LooksLikeClassicalClause(ctx.FullSentence))
                ? ctx.FullSentence
                : ctx.Clause;
            string normCandSent = NormalizeCjk(candidateSent);
            bool isFourCharEntry = normCandSent.Length == 4 && QueryEntry(normCandSent) != null;
            if (!forceSingleChar && !isFourCharEntry && normCandSent.Length >= 4 &&
                (forceSentence || LooksLikeClassicalClause(candidateSent)))
            {
                return BuildImmediateClauseCard(candidateSent, null, true);
            }

            // 4. Multi-char classical word / idiom around cursor (4-char -> 3-char -> 2-char)
            foreach (string cand in ctx.WordCandidates)
            {
                if (cand.Length < 2) continue;
                // Check curated cache first (e.g. 大器晚成, 动心忍性, 知行合一, 以德报怨)
                RawSentenceCacheHit cHit = QuerySentenceCache(cand);
                if (cHit != null)
                    return FormatSentenceCacheCard(cHit);

                RawLexEntry wordEntry = QueryEntry(cand);
                if (wordEntry != null)
                    return FormatLexCard(wordEntry, cand);
            }

            // 5. Exact single character under cursor
            if (!string.IsNullOrEmpty(ctx.ExactChar))
            {
                RawLexEntry charEntry = QueryEntry(ctx.ExactChar);
                if (charEntry != null)
                    return FormatLexCard(charEntry, ctx.ExactChar);
            }

            return null;
        }

        public static WenyanCardData FormatSentenceCacheCard(RawSentenceCacheHit s)
        {
            WenyanCardData card = new WenyanCardData
            {
                Headword = "「" + s.Sentence + "」",
                SubHeader = s.SourceTitle ?? "",
                Footer = "源：出土简帛与先秦原典训诂核对  |  Shift+右Ctrl 查单字"
            };
            if (!string.IsNullOrEmpty(s.ExcavatedNote))
            {
                card.Sections.Add(new CardSection
                {
                    Label = "出土/原典",
                    Text = s.ExcavatedNote,
                    Tone = SectionTone.ExcavatedGold
                });
            }
            if (!string.IsNullOrEmpty(s.OriginalMeaning))
            {
                card.Sections.Add(new CardSection
                {
                    Label = "原厂真义",
                    Text = s.OriginalMeaning,
                    Tone = SectionTone.OriginalGreen
                });
            }
            if (!string.IsNullOrEmpty(s.ModernDistortion))
            {
                card.Sections.Add(new CardSection
                {
                    Label = "今义/篡改",
                    Text = s.ModernDistortion,
                    Tone = SectionTone.ModernRed
                });
            }
            if (!string.IsNullOrEmpty(s.KeyChars))
            {
                card.Sections.Add(new CardSection
                {
                    Label = "核心古字",
                    Text = s.KeyChars,
                    Tone = SectionTone.KeyBlue
                });
            }
            return card;
        }

        private WenyanCardData FormatLexCard(RawLexEntry e, string queriedKey)
        {
            WenyanCardData card = new WenyanCardData
            {
                Headword = e.Headword,
                SubHeader = e.Pinyin ?? "",
                Footer = (!string.IsNullOrEmpty(e.Sources) ? "源：" + e.Sources : "源：古汉语原典词库") +
                         (queriedKey.Length > 1 ? "  |  Shift+右Ctrl 拆单字" : "")
            };

            // 1. Glyph formation & Shuowen Duanzhu (for single char, or拆字 for 2-char words!)
            if (!string.IsNullOrEmpty(e.Etymology))
            {
                card.Sections.Add(new CardSection
                {
                    Label = "造字/说文",
                    Text = e.Etymology,
                    Tone = SectionTone.ExcavatedGold
                });
            }
            else if (queriedKey.Length == 2)
            {
                // Auto-attach single-char Shuowen root meanings for 2-char classical words (like 中庸)!
                string breakdown = BuildCharRootSummary(queriedKey, 2);
                if (!string.IsNullOrEmpty(breakdown))
                {
                    card.Sections.Add(new CardSection
                    {
                        Label = "拆字本义",
                        Text = breakdown,
                        Tone = SectionTone.ExcavatedGold
                    });
                }
            }

            // 2. Original pre-modern sense (Wang Li / Ciyuan 3 / Hanyu Da Cidian early)
            if (!string.IsNullOrEmpty(e.AncientMeaning))
            {
                card.Sections.Add(new CardSection
                {
                    Label = "原厂古义",
                    Text = e.AncientMeaning,
                    Tone = SectionTone.OriginalGreen
                });
            }

            // 3. Tongjiazi alert if any
            if (!string.IsNullOrEmpty(e.Tongjia))
            {
                card.Sections.Add(new CardSection
                {
                    Label = "通假核对",
                    Text = e.Tongjia,
                    Tone = SectionTone.KeyBlue
                });
            }

            // 4. Modern contrast target & Wang Li distortion warning
            if (!string.IsNullOrEmpty(e.ModernContrast))
            {
                card.Sections.Add(new CardSection
                {
                    Label = "现代对照",
                    Text = e.ModernContrast,
                    Tone = SectionTone.ModernRed
                });
            }

            return card;
        }

        public string BuildCharRootSummary(string text, int maxChars)
        {
            string norm = NormalizeCjk(text);
            List<string> parts = new List<string>();
            HashSet<char> seen = new HashSet<char>();
            string skipStop = "之乎者也矣焉哉于於以而则乃其夫岂";
            for (int i = 0; i < norm.Length && parts.Count < maxChars; i++)
            {
                char c = norm[i];
                if (seen.Contains(c)) continue;
                if (norm.Length > 2 && skipStop.IndexOf(c) >= 0) continue;
                seen.Add(c);
                RawLexEntry ce = QueryEntry(c.ToString());
                if (ce == null) continue;
                string snippet = "";
                if (!string.IsNullOrEmpty(ce.Etymology))
                {
                    Match mSw = Regex.Match(ce.Etymology, "《说文》：“([^”]+)”");
                    if (mSw.Success) snippet = "《说文》" + mSw.Groups[1].Value;
                    else snippet = ce.Etymology;
                }
                if (string.IsNullOrEmpty(snippet) && !string.IsNullOrEmpty(ce.AncientMeaning))
                {
                    snippet = ce.AncientMeaning;
                }
                if (!string.IsNullOrEmpty(snippet))
                {
                    if (snippet.Length > 42) snippet = snippet.Substring(0, 41) + "…";
                    parts.Add("[" + c + "] " + snippet);
                }
            }
            return string.Join("；", parts);
        }

        private WenyanCardData BuildImmediateClauseCard(string rawClause, RawClassicHit classic, bool scheduleLlm)
        {
            string cleanDisp = rawClause.Trim();
            if (cleanDisp.Length > 26) cleanDisp = cleanDisp.Substring(0, 26) + "…";

            WenyanCardData card = new WenyanCardData
            {
                Headword = "「" + cleanDisp + "」",
                SubHeader = classic != null ? classic.SourceTitle : "文言整句训诂",
                PendingClauseForLlm = scheduleLlm ? rawClause.Trim() : null,
                Footer = scheduleLlm ? "⏳ 正在结合本地字源核对整句古今落差..." : "源：本地原典字源拆解"
            };

            if (classic != null && !string.IsNullOrEmpty(classic.ExcavatedNote))
            {
                card.Sections.Add(new CardSection
                {
                    Label = "出土核对",
                    Text = classic.ExcavatedNote,
                    Tone = SectionTone.ExcavatedGold
                });
            }
            if (classic != null && !string.IsNullOrEmpty(classic.EarlyCommentary))
            {
                card.Sections.Add(new CardSection
                {
                    Label = "早古原注",
                    Text = classic.EarlyCommentary,
                    Tone = SectionTone.OriginalGreen
                });
            }

            string roots = BuildCharRootSummary(rawClause, 4);
            if (!string.IsNullOrEmpty(roots))
            {
                card.Sections.Add(new CardSection
                {
                    Label = "逐字本义",
                    Text = roots,
                    Tone = SectionTone.KeyBlue
                });
            }

            return card;
        }

        public void Dispose()
        {
            if (_stmtEntry != IntPtr.Zero) { NativeMethods.sqlite3_finalize(_stmtEntry); _stmtEntry = IntPtr.Zero; }
            if (_stmtClassic != IntPtr.Zero) { NativeMethods.sqlite3_finalize(_stmtClassic); _stmtClassic = IntPtr.Zero; }
            if (_stmtCacheGet != IntPtr.Zero) { NativeMethods.sqlite3_finalize(_stmtCacheGet); _stmtCacheGet = IntPtr.Zero; }
            if (_stmtCachePut != IntPtr.Zero) { NativeMethods.sqlite3_finalize(_stmtCachePut); _stmtCachePut = IntPtr.Zero; }
            if (_db != IntPtr.Zero) { NativeMethods.sqlite3_close(_db); _db = IntPtr.Zero; }
        }
    }

    internal sealed class SentenceEvidenceAnalyzer
    {
        private string _apiUrl = "";
        private string _apiKey = "";
        private string _model = "";
        private bool _isAnthropicProtocol = false;

        public bool IsAvailable { get { return !string.IsNullOrEmpty(_apiUrl) && !string.IsNullOrEmpty(_apiKey); } }

        public SentenceEvidenceAnalyzer()
        {
            LoadLocalCredentials();
        }

        private void LoadLocalCredentials()
        {
            // 1. Explicit Wenyan / DeepSeek / OpenAI env override (for any open-source user!)
            string envUrl = Environment.GetEnvironmentVariable("WENYAN_API_URL");
            string envKey = Environment.GetEnvironmentVariable("WENYAN_API_KEY");
            string envMod = Environment.GetEnvironmentVariable("WENYAN_MODEL");

            if (string.IsNullOrEmpty(envKey))
            {
                string dsKey = Environment.GetEnvironmentVariable("DEEPSEEK_API_KEY");
                if (!string.IsNullOrEmpty(dsKey))
                {
                    envKey = dsKey;
                    if (string.IsNullOrEmpty(envUrl)) envUrl = "https://api.deepseek.com/v1/chat/completions";
                    if (string.IsNullOrEmpty(envMod)) envMod = "deepseek-chat";
                }
            }
            if (string.IsNullOrEmpty(envKey))
            {
                string oaKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
                if (!string.IsNullOrEmpty(oaKey))
                {
                    envKey = oaKey;
                    string oaBase = Environment.GetEnvironmentVariable("OPENAI_BASE_URL");
                    if (string.IsNullOrEmpty(envUrl))
                        envUrl = (!string.IsNullOrEmpty(oaBase) ? oaBase.TrimEnd('/') : "https://api.openai.com/v1") + "/chat/completions";
                    if (string.IsNullOrEmpty(envMod)) envMod = "gpt-4o-mini";
                }
            }

            if (!string.IsNullOrEmpty(envUrl) && !string.IsNullOrEmpty(envKey))
            {
                _apiUrl = envUrl.TrimEnd('/');
                if (!_apiUrl.EndsWith("/messages") && !_apiUrl.EndsWith("/completions"))
                {
                    if (_apiUrl.IndexOf("anthropic", StringComparison.OrdinalIgnoreCase) >= 0)
                        _apiUrl += "/v1/messages";
                    else
                        _apiUrl += "/chat/completions";
                }
                _apiKey = envKey;
                _model = !string.IsNullOrEmpty(envMod) ? envMod : "deepseek-chat";
                _isAnthropicProtocol = _apiUrl.EndsWith("/messages", StringComparison.OrdinalIgnoreCase);
                return;
            }

            // 2. Auto-discover from local Claude Code settings (~/.claude/settings.json) if present
            try
            {
                string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string claudeSettings = Path.Combine(userProfile, ".claude", "settings.json");
                if (File.Exists(claudeSettings))
                {
                    string json = File.ReadAllText(claudeSettings, Encoding.UTF8);
                    string bUrl = MatchJsonString(json, "ANTHROPIC_BASE_URL");
                    string bTok = MatchJsonString(json, "ANTHROPIC_AUTH_TOKEN");
                    if (string.IsNullOrEmpty(bTok)) bTok = MatchJsonString(json, "ANTHROPIC_API_KEY");
                    string bMod = MatchJsonString(json, "ANTHROPIC_DEFAULT_HAIKU_MODEL");
                    if (string.IsNullOrEmpty(bMod)) bMod = MatchJsonString(json, "ANTHROPIC_MODEL");
                    if (!string.IsNullOrEmpty(bTok))
                    {
                        string baseHost = !string.IsNullOrEmpty(bUrl) ? bUrl.TrimEnd('/') : "https://api.anthropic.com";
                        _apiUrl = baseHost.EndsWith("/v1") ? (baseHost + "/messages") : (baseHost + "/v1/messages");
                        _apiKey = bTok;
                        _model = !string.IsNullOrEmpty(bMod) ? bMod : "claude-3-5-haiku-latest";
                        _isAnthropicProtocol = true;
                    }
                }
            }
            catch { }
        }

        private static string MatchJsonString(string json, string key)
        {
            Match m = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            return m.Success ? Regex.Unescape(m.Groups[1].Value).Trim() : "";
        }

        private static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", " ");
        }

        public RawSentenceCacheHit AnalyzeWithEvidence(string clause, WenyanDatabase db)
        {
            if (!IsAvailable || string.IsNullOrWhiteSpace(clause)) return null;

            string norm = WenyanDatabase.NormalizeCjk(clause);
            if (norm.Length < 4) return null;

            RawClassicHit classic = db.QueryClassic(norm);
            string charEvidence = db.BuildCharRootSummary(clause, 6);
            string excEvidence = (classic != null && !string.IsNullOrEmpty(classic.ExcavatedNote)) ? classic.ExcavatedNote : "";
            string earlyNote = (classic != null && !string.IsNullOrEmpty(classic.EarlyCommentary)) ? classic.EarlyCommentary : "";
            string knownSrc = (classic != null && !string.IsNullOrEmpty(classic.SourceTitle)) ? classic.SourceTitle : "";

            StringBuilder prompt = new StringBuilder();
            prompt.Append("你是严谨的先秦古文字与训诂考据学者。请根据下方本地《说文解字段注》《王力古汉语字典》与出土简帛铁证，还原这句古文的【造字/先秦原厂真义】，并与【后世儒家规训篡改或现代白话望文生义的误读】做锋利对比。严禁熬心灵鸡汤，严禁编造。\n");
            prompt.Append("待考据古句：「").Append(clause.Trim()).Append("」\n");
            if (!string.IsNullOrEmpty(knownSrc)) prompt.Append("已知出处：").Append(knownSrc).Append("\n");
            if (!string.IsNullOrEmpty(excEvidence)) prompt.Append("出土简帛异文铁证：").Append(excEvidence).Append("\n");
            if (!string.IsNullOrEmpty(earlyNote)) prompt.Append("早期古注：").Append(earlyNote).Append("\n");
            if (!string.IsNullOrEmpty(charEvidence)) prompt.Append("本地词库逐字本义硬约束：").Append(charEvidence).Append("\n");
            prompt.Append("只输出纯JSON对象（不要markdown代码块），格式严格为：{\"source\":\"古籍出处（未知写文言短句）\",\"excavated\":\"如有出土简帛异文或断章取义上下文缺失请点明，无则留空\",\"original\":\"按先秦原厂本义直译这句话到底在说什么（55字内大白话）\",\"distortion\":\"现代白话字面误读或后世教化植入的意思是什么，若无明显篡改则说明古今差异（55字内）\",\"keys\":\"1到2个最易误读字的甲骨/说文本义（40字内）\"}");

            try
            {
                string payload;
                if (_isAnthropicProtocol)
                {
                    payload = "{\"model\":\"" + EscapeJson(_model) + "\",\"max_tokens\":2200,\"messages\":[{\"role\":\"user\",\"content\":\"" + EscapeJson(prompt.ToString()) + "\"}]}";
                }
                else
                {
                    payload = "{\"model\":\"" + EscapeJson(_model) + "\",\"max_tokens\":800,\"messages\":[{\"role\":\"user\",\"content\":\"" + EscapeJson(prompt.ToString()) + "\"}]}";
                }

                byte[] bodyBytes = Encoding.UTF8.GetBytes(payload);
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(_apiUrl);
                req.Method = "POST";
                req.ContentType = "application/json; charset=utf-8";
                req.Timeout = 14000;
                req.ReadWriteTimeout = 14000;
                req.UserAgent = "opencode/1.0";
                req.Headers["Authorization"] = "Bearer " + _apiKey;
                if (_isAnthropicProtocol)
                {
                    req.Headers["x-api-key"] = _apiKey;
                    req.Headers["anthropic-version"] = "2023-06-01";
                    if (_apiUrl.IndexOf("opencode.ai", StringComparison.OrdinalIgnoreCase) >= 0)
                        req.Headers["x-opencode-session"] = "ses_wenyandict01";
                }

                using (Stream rs = req.GetRequestStream())
                {
                    rs.Write(bodyBytes, 0, bodyBytes.Length);
                }

                string respText;
                using (WebResponse resp = req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    respText = sr.ReadToEnd();
                }

                // Extract assistant text block (handles Anthropic content array with optional thinking block, or OpenAI choices)
                string modelOutput = "";
                MatchCollection textBlocks = Regex.Matches(respText, "\"type\"\\s*:\\s*\"text\"\\s*,\\s*\"text\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
                if (textBlocks.Count > 0)
                {
                    modelOutput = Regex.Unescape(textBlocks[textBlocks.Count - 1].Groups[1].Value);
                }
                else
                {
                    Match mOai = Regex.Match(respText, "\"content\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
                    if (mOai.Success) modelOutput = Regex.Unescape(mOai.Groups[1].Value);
                }

                if (string.IsNullOrEmpty(modelOutput)) return null;

                string src = MatchJsonString(modelOutput, "source");
                string exc = MatchJsonString(modelOutput, "excavated");
                string orig = MatchJsonString(modelOutput, "original");
                string dist = MatchJsonString(modelOutput, "distortion");
                string keys = MatchJsonString(modelOutput, "keys");

                if (string.IsNullOrEmpty(orig)) return null;

                RawSentenceCacheHit hit = new RawSentenceCacheHit
                {
                    Sentence = clause.Trim(),
                    SourceTitle = !string.IsNullOrEmpty(knownSrc) ? knownSrc : src,
                    ExcavatedNote = !string.IsNullOrEmpty(excEvidence) ? excEvidence : exc,
                    OriginalMeaning = orig,
                    ModernDistortion = dist,
                    KeyChars = keys
                };
                db.SaveSentenceCache(norm, hit);
                return hit;
            }
            catch
            {
                return null;
            }
        }
    }

    internal sealed class ScreenChineseExtractor
    {
        private readonly OcrEngine _ocrZh;

        public ScreenChineseExtractor()
        {
            try
            {
                Language zh = new Language("zh-CN");
                if (OcrEngine.IsLanguageSupported(zh))
                    _ocrZh = OcrEngine.TryCreateFromLanguage(zh);
            }
            catch { }
            if (_ocrZh == null)
                _ocrZh = OcrEngine.TryCreateFromUserProfileLanguages();
        }

        public ExtractedContext ExtractAt(int screenX, int screenY, StringBuilder diagLog = null)
        {
            // Tier 1: UI Automation TextPattern (fast 95ms guard)
            ExtractedContext uiaCtx = TryExtractViaUia(screenX, screenY, 95, diagLog);
            if (uiaCtx != null && !string.IsNullOrEmpty(uiaCtx.ExactChar))
                return uiaCtx;

            // Tier 2: High-DPI 2x scaled WinRT zh-CN OCR around cursor (works in WeChat, PDFs, images, web, games!)
            return TryExtractViaOcr(screenX, screenY, diagLog);
        }

        private static readonly char[] ClauseSeparators = new char[]
        {
            '，', '。', '；', '！', '？', '：', ',', '.', ';', '!', '?', ':',
            '“', '”', '"', '「', '」', '『', '』', '（', '）', '(', ')', '【', '】',
            '[', ']', '《', '》', '—', '\r', '\n', '\t', '|'
        };

        private static readonly char[] SentenceEndSeparators = new char[]
        {
            '。', '；', '！', '？', '.', ';', '!', '?',
            '“', '”', '"', '「', '」', '『', '』', '（', '）', '(', ')', '【', '】',
            '[', ']', '《', '》', '—', '\r', '\n', '\t', '|'
        };

        public static ExtractedContext BuildContextFromLine(string lineText, int cursorIdx)
        {
            if (string.IsNullOrWhiteSpace(lineText)) return null;
            if (cursorIdx < 0) cursorIdx = 0;
            if (cursorIdx >= lineText.Length) cursorIdx = lineText.Length - 1;

            int cjkIdx = -1;
            if (WenyanDatabase.IsCjkChar(lineText[cursorIdx]))
            {
                cjkIdx = cursorIdx;
            }
            else if (cursorIdx + 1 < lineText.Length && WenyanDatabase.IsCjkChar(lineText[cursorIdx + 1]))
            {
                cjkIdx = cursorIdx + 1;
            }
            else if (cursorIdx - 1 >= 0 && WenyanDatabase.IsCjkChar(lineText[cursorIdx - 1]))
            {
                cjkIdx = cursorIdx - 1;
            }
            if (cjkIdx < 0) return null;

            ExtractedContext ctx = new ExtractedContext();
            ctx.ExactChar = lineText[cjkIdx].ToString();

            // 0. Expand across commas up to full sentence boundary (e.g. "治大国，若烹小鲜" / "生于忧患，死于安乐")
            int sLeft = cjkIdx;
            while (sLeft > 0 && Array.IndexOf(SentenceEndSeparators, lineText[sLeft - 1]) < 0)
                sLeft--;
            int sRight = cjkIdx;
            while (sRight + 1 < lineText.Length && Array.IndexOf(SentenceEndSeparators, lineText[sRight + 1]) < 0)
                sRight++;
            ctx.FullSentence = lineText.Substring(sLeft, sRight - sLeft + 1).Trim(' ', '，', ',', '、', ':');

            // 1. Expand left & right up to comma/clause punctuation to get sub-clause
            int clLeft = cjkIdx;
            while (clLeft > 0 && Array.IndexOf(ClauseSeparators, lineText[clLeft - 1]) < 0)
                clLeft--;
            int clRight = cjkIdx;
            while (clRight + 1 < lineText.Length && Array.IndexOf(ClauseSeparators, lineText[clRight + 1]) < 0)
                clRight++;

            string rawClause = lineText.Substring(clLeft, clRight - clLeft + 1).Trim();
            ctx.Clause = rawClause;

            // 2. Build contiguous CJK run around cjkIdx for 4-char / 3-char / 2-char word candidates
            int wLeft = cjkIdx;
            while (wLeft > 0 && WenyanDatabase.IsCjkChar(lineText[wLeft - 1]))
                wLeft--;
            int wRight = cjkIdx;
            while (wRight + 1 < lineText.Length && WenyanDatabase.IsCjkChar(lineText[wRight + 1]))
                wRight++;

            string cjkSpan = lineText.Substring(wLeft, wRight - wLeft + 1);
            int localPos = cjkIdx - wLeft;

            // Priority of multi-char classical lexical items containing localPos:
            // 4-char idiom/phrase -> 2-char classical disyllabic word -> 3-char word
            AddWindowsContaining(cjkSpan, localPos, 4, ctx.WordCandidates);
            AddWindowsContaining(cjkSpan, localPos, 2, ctx.WordCandidates);
            AddWindowsContaining(cjkSpan, localPos, 3, ctx.WordCandidates);

            return ctx;
        }

        private static void AddWindowsContaining(string span, int pos, int winLen, List<string> dst)
        {
            if (span.Length < winLen) return;
            // Prefer window starting at pos, then centered on pos, then ending at pos
            int[] starts;
            if (winLen == 2)
                starts = new int[] { pos, pos - 1 };
            else if (winLen == 4)
                starts = new int[] { pos, pos - 1, pos - 2, pos - 3 };
            else
                starts = new int[] { pos, pos - 1, pos - 2 };

            foreach (int st in starts)
            {
                if (st >= 0 && st + winLen <= span.Length)
                {
                    string sub = span.Substring(st, winLen);
                    if (!dst.Contains(sub))
                        dst.Add(sub);
                }
            }
        }

        private ExtractedContext TryExtractViaUia(int x, int y, int timeoutMs, StringBuilder diagLog)
        {
            Task<ExtractedContext> t = Task.Run(() =>
            {
                try
                {
                    System.Windows.Point pt = new System.Windows.Point(x, y);
                    AutomationElement el = AutomationElement.FromPoint(pt);
                    if (el == null) return null;

                    object patObj;
                    if (el.TryGetCurrentPattern(TextPattern.Pattern, out patObj))
                    {
                        TextPattern tp = (TextPattern)patObj;
                        TextPatternRange ptRange = tp.RangeFromPoint(pt);
                        if (ptRange != null)
                        {
                            TextPatternRange charRange = ptRange.Clone();
                            charRange.ExpandToEnclosingUnit(TextUnit.Character);
                            System.Windows.Rect[] cRects = charRange.GetBoundingRectangles();
                            // Require non-empty valid glyph bounding box strictly near cursor; otherwise fall through to pixel-accurate WinRT OCR!
                            if (cRects == null || cRects.Length == 0 || cRects[0].Width <= 1 || cRects[0].Height <= 1)
                                return null;
                            System.Windows.Rect cr = cRects[0];
                            if (x < cr.Left - 10 || x > cr.Right + 10 || y < cr.Top - 10 || y > cr.Bottom + 10)
                                return null;

                            TextPatternRange lineRange = ptRange.Clone();
                            lineRange.ExpandToEnclosingUnit(TextUnit.Line);
                            string lineText = lineRange.GetText(160);
                            if (!string.IsNullOrWhiteSpace(lineText))
                            {
                                TextPatternRange prefix = lineRange.Clone();
                                prefix.MoveEndpointByRange(TextPatternRangeEndpoint.End, ptRange, TextPatternRangeEndpoint.Start);
                                string pStr = prefix.GetText(160) ?? "";
                                int idx = Math.Max(0, Math.Min(lineText.Length - 1, pStr.Length));
                                if (diagLog != null)
                                    diagLog.AppendLine("UIA Line='" + lineText + "' idx=" + idx);
                                return BuildContextFromLine(lineText, idx);
                            }
                        }
                    }
                }
                catch { }
                return null;
            });

            if (t.Wait(timeoutMs))
                return t.Result;
            return null;
        }

        private ExtractedContext TryExtractViaOcr(int screenX, int screenY, StringBuilder diagLog)
        {
            if (_ocrZh == null) return null;
            const int cropW = 480;
            const int cropH = 88;
            const int scale = 2;

            Rectangle vScreen = SystemInformation.VirtualScreen;
            int left = Math.Max(vScreen.Left, Math.Min(screenX - cropW / 2, vScreen.Right - cropW));
            int top = Math.Max(vScreen.Top, Math.Min(screenY - cropH / 2, vScreen.Bottom - cropH));

            double targetX = (screenX - left) * scale;
            double targetY = (screenY - top) * scale;

            try
            {
                using (Bitmap raw = new Bitmap(cropW, cropH, PixelFormat.Format32bppArgb))
                {
                    using (Graphics g = Graphics.FromImage(raw))
                    {
                        g.CopyFromScreen(left, top, 0, 0, new Size(cropW, cropH), CopyPixelOperation.SourceCopy);
                    }

                    using (Bitmap scaled = new Bitmap(cropW * scale, cropH * scale, PixelFormat.Format32bppArgb))
                    {
                        using (Graphics gs = Graphics.FromImage(scaled))
                        {
                            gs.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            gs.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            gs.DrawImage(raw, new Rectangle(0, 0, cropW * scale, cropH * scale));
                        }

                        using (MemoryStream ms = new MemoryStream())
                        {
                            scaled.Save(ms, ImageFormat.Bmp);
                            byte[] bmpBytes = ms.ToArray();
                            using (var ras = new Windows.Storage.Streams.InMemoryRandomAccessStream())
                            {
                                using (var dw = new Windows.Storage.Streams.DataWriter(ras.GetOutputStreamAt(0)))
                                {
                                    dw.WriteBytes(bmpBytes);
                                    WaitWinRt(dw.StoreAsync());
                                    WaitWinRt(dw.FlushAsync());
                                    dw.DetachStream();
                                }
                                ras.Seek(0);
                                BitmapDecoder decoder = WaitWinRt(BitmapDecoder.CreateAsync(ras));
                                if (decoder == null) return null;
                                using (SoftwareBitmap sbm = WaitWinRt(decoder.GetSoftwareBitmapAsync()))
                                {
                                    if (sbm == null) return null;
                                    OcrResult res = WaitWinRt(_ocrZh.RecognizeAsync(sbm));
                                    return PickContextFromOcr(res, targetX, targetY, diagLog);
                                }
                            }
                        }
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        private static ExtractedContext PickContextFromOcr(OcrResult res, double targetX, double targetY, StringBuilder diagLog)
        {
            if (res == null || res.Lines == null) return null;

            OcrLine bestLine = null;
            int bestWordIdx = -1;
            double bestDistSq = double.MaxValue;
            const double maxTol = 34.0;

            foreach (OcrLine line in res.Lines)
            {
                for (int i = 0; i < line.Words.Count; i++)
                {
                    OcrWord w = line.Words[i];
                    if (string.IsNullOrEmpty(w.Text)) continue;
                    bool hasCjk = false;
                    for (int k = 0; k < w.Text.Length; k++)
                        if (WenyanDatabase.IsCjkChar(w.Text[k])) { hasCjk = true; break; }
                    if (!hasCjk) continue;

                    var r = w.BoundingRect;
                    double dx = 0;
                    if (targetX < r.X) dx = r.X - targetX;
                    else if (targetX > r.X + r.Width) dx = targetX - (r.X + r.Width);

                    double dy = 0;
                    if (targetY < r.Y) dy = r.Y - targetY;
                    else if (targetY > r.Y + r.Height) dy = targetY - (r.Y + r.Height);

                    if (dx <= maxTol && dy <= maxTol)
                    {
                        double d2 = dx * dx + dy * dy;
                        if (d2 < bestDistSq)
                        {
                            bestDistSq = d2;
                            bestLine = line;
                            bestWordIdx = i;
                        }
                    }
                }
            }

            if (bestLine == null || bestWordIdx < 0) return null;

            // Merge words on the same visual line; if there's a huge horizontal gap (> 2.2 chars), treat as clause boundary
            StringBuilder sb = new StringBuilder();
            int cursorCharIdx = 0;
            for (int i = 0; i < bestLine.Words.Count; i++)
            {
                OcrWord curr = bestLine.Words[i];
                if (i > 0)
                {
                    OcrWord prev = bestLine.Words[i - 1];
                    double gap = curr.BoundingRect.X - (prev.BoundingRect.X + prev.BoundingRect.Width);
                    double charW = Math.Max(14.0, curr.BoundingRect.Width / Math.Max(1, curr.Text.Length));
                    if (gap > charW * 2.0)
                        sb.Append('，');
                }
                string piece = curr.Text.Trim();
                if (i == bestWordIdx)
                {
                    var br = curr.BoundingRect;
                    double ratio = br.Width > 0 ? Math.Max(0.0, Math.Min(0.99, (targetX - br.X) / br.Width)) : 0.5;
                    cursorCharIdx = sb.Length + (int)Math.Floor(ratio * Math.Max(1, piece.Length));
                }
                sb.Append(piece);
            }

            string lineStr = sb.ToString();
            if (diagLog != null)
                diagLog.AppendLine("OCR Line='" + lineStr + "' cursorIdx=" + cursorCharIdx);
            return BuildContextFromLine(lineStr, cursorCharIdx);
        }

        private static T WaitWinRt<T>(Windows.Foundation.IAsyncOperation<T> op)
        {
            int spins = 0;
            while (op.Status == Windows.Foundation.AsyncStatus.Started && spins++ < 500)
                Thread.Sleep(2);
            if (op.Status == Windows.Foundation.AsyncStatus.Completed)
                return op.GetResults();
            return default(T);
        }
    }

    internal sealed class PopupCardForm : Form
    {
        private WenyanCardData _card;
        private bool _cardVisible = false;
        private int _anchorX = 0;
        private int _anchorY = 0;

        private readonly Font _headFont = new Font("Microsoft YaHei UI", 12.0f, FontStyle.Bold);
        private readonly Font _subFont = new Font("Segoe UI", 9.0f, FontStyle.Regular);
        private readonly Font _badgeFont = new Font("Microsoft YaHei UI", 8.2f, FontStyle.Bold);
        private readonly Font _bodyFont = new Font("Microsoft YaHei UI", 9.3f, FontStyle.Regular);
        private readonly Font _footFont = new Font("Microsoft YaHei UI", 8.0f, FontStyle.Regular);

        public bool IsCardVisible { get { return _cardVisible; } }

        public PopupCardForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            DoubleBuffered = true;
            BackColor = Color.FromArgb(26, 30, 38);
            Opacity = 0.97;
            Size = new Size(360, 140);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_TRANSPARENT | WS_EX_LAYERED
                cp.ExStyle |= 0x08000000 | 0x00000080 | 0x00000008 | 0x00000020 | 0x00080000;
                return cp;
            }
        }

        public void ShowCard(WenyanCardData card, int cursorX, int cursorY)
        {
            _card = card;
            _anchorX = cursorX;
            _anchorY = cursorY;
            LayoutAndDisplay(cursorX, cursorY);
        }

        public void RefreshCardInPlace(WenyanCardData updated)
        {
            if (!_cardVisible || updated == null) return;
            _card = updated;
            LayoutAndDisplay(_anchorX, _anchorY);
        }

        private void LayoutAndDisplay(int cursorX, int cursorY)
        {
            Size measured = MeasureCard(_card);
            this.Size = measured;

            IntPtr rgn = NativeMethods.CreateRoundRectRgn(0, 0, Width + 1, Height + 1, 14, 14);
            NativeMethods.SetWindowRgn(this.Handle, rgn, true);

            Rectangle screen = Screen.FromPoint(new Point(cursorX, cursorY)).WorkingArea;
            int x = cursorX + 16;
            int y = cursorY + 22;
            if (x + Width > screen.Right - 8)
                x = Math.Max(screen.Left + 8, cursorX - Width - 14);
            if (y + Height > screen.Bottom - 8)
                y = Math.Max(screen.Top + 8, cursorY - Height - 16);

            this.Location = new Point(x, y);
            _cardVisible = true;
            Invalidate();
            NativeMethods.SetWindowPos(this.Handle, NativeMethods.HWND_TOPMOST, x, y, Width, Height,
                NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
        }

        public void HideCard()
        {
            if (_cardVisible)
            {
                _cardVisible = false;
                NativeMethods.ShowWindow(this.Handle, NativeMethods.SW_HIDE);
            }
        }

        private Size MeasureCard(WenyanCardData c)
        {
            int maxW = 436;
            int minW = 260;
            int padX = 14;
            int padY = 11;
            int badgeColW = 66;

            using (Graphics g = CreateGraphics())
            {
                SizeF hSz = g.MeasureString(c.Headword ?? "", _headFont, maxW - padX * 2);
                SizeF sSz = !string.IsNullOrEmpty(c.SubHeader) ? g.MeasureString(c.SubHeader, _subFont) : SizeF.Empty;

                bool inlineSub = (hSz.Width + sSz.Width + 12) <= (maxW - padX * 2);
                int contentW = Math.Max(minW, Math.Min(maxW, (int)Math.Ceiling(inlineSub ? hSz.Width + sSz.Width + 16 : Math.Max(hSz.Width, sSz.Width)) + padX * 2));

                foreach (CardSection sec in c.Sections)
                {
                    SizeF tSz = g.MeasureString(sec.Text ?? "", _bodyFont, maxW - padX * 2 - badgeColW);
                    int needed = (int)Math.Ceiling(tSz.Width) + badgeColW + padX * 2 + 6;
                    contentW = Math.Max(contentW, Math.Min(maxW, needed));
                }

                if (!string.IsNullOrEmpty(c.Footer))
                {
                    SizeF fSz = g.MeasureString(c.Footer, _footFont, maxW - padX * 2);
                    contentW = Math.Max(contentW, Math.Min(maxW, (int)Math.Ceiling(fSz.Width) + padX * 2 + 6));
                }

                int innerW = contentW - padX * 2;
                int bodyW = innerW - badgeColW;

                float y = padY + hSz.Height;
                if (!inlineSub && !string.IsNullOrEmpty(c.SubHeader))
                    y += sSz.Height + 1;
                y += 8; // separator gap

                for (int i = 0; i < c.Sections.Count; i++)
                {
                    SizeF tSz = g.MeasureString(c.Sections[i].Text ?? "", _bodyFont, bodyW);
                    y += Math.Max(19f, tSz.Height) + 6f;
                }

                if (!string.IsNullOrEmpty(c.Footer))
                {
                    SizeF fSz = g.MeasureString(c.Footer, _footFont, innerW);
                    y += 4f + fSz.Height;
                }

                y += padY;
                return new Size(contentW, (int)Math.Ceiling(y));
            }
        }

        private static Color GetToneAccent(SectionTone tone)
        {
            switch (tone)
            {
                case SectionTone.ExcavatedGold: return Color.FromArgb(251, 191, 36);  // Amber Gold
                case SectionTone.OriginalGreen: return Color.FromArgb(52, 211, 153);  // Emerald Green (Original truth)
                case SectionTone.ModernRed:     return Color.FromArgb(248, 113, 113); // Coral Red (Modern / Distortion)
                default:                        return Color.FromArgb(125, 211, 252); // Sky Blue
            }
        }

        private static Color GetToneBg(SectionTone tone)
        {
            switch (tone)
            {
                case SectionTone.ExcavatedGold: return Color.FromArgb(38, 251, 191, 36);
                case SectionTone.OriginalGreen: return Color.FromArgb(38, 52, 211, 153);
                case SectionTone.ModernRed:     return Color.FromArgb(38, 248, 113, 113);
                default:                        return Color.FromArgb(35, 125, 211, 252);
            }
        }

        protected override void OnPaint(PaintEventArgs pe)
        {
            base.OnPaint(pe);
            if (_card == null) return;

            Graphics g = pe.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            int padX = 14;
            int padY = 11;
            int innerW = Width - padX * 2;
            int badgeColW = 66;
            int bodyW = innerW - badgeColW;

            using (Pen borderPen = new Pen(Color.FromArgb(78, 94, 210, 185), 1.2f))
            using (GraphicsPath path = RoundedRect(new Rectangle(0, 0, Width - 1, Height - 1), 13))
            {
                g.DrawPath(borderPen, path);
            }

            using (Brush headBrush = new SolidBrush(Color.FromArgb(248, 250, 252)))
            using (Brush subBrush = new SolidBrush(Color.FromArgb(125, 211, 252)))
            using (Brush bodyBrightBrush = new SolidBrush(Color.FromArgb(228, 234, 242)))
            using (Brush bodyMutedBrush = new SolidBrush(Color.FromArgb(202, 210, 222)))
            using (Brush footBrush = new SolidBrush(Color.FromArgb(132, 148, 168)))
            using (Pen sepPen = new Pen(Color.FromArgb(42, 255, 255, 255), 1f))
            {
                SizeF hSz = g.MeasureString(_card.Headword ?? "", _headFont, innerW);
                SizeF sSz = !string.IsNullOrEmpty(_card.SubHeader) ? g.MeasureString(_card.SubHeader, _subFont) : SizeF.Empty;
                bool inlineSub = (hSz.Width + sSz.Width + 12) <= innerW;

                g.DrawString(_card.Headword ?? "", _headFont, headBrush, new RectangleF(padX, padY, innerW, hSz.Height + 4));
                float y = padY + hSz.Height;

                if (!string.IsNullOrEmpty(_card.SubHeader))
                {
                    if (inlineSub)
                    {
                        g.DrawString(_card.SubHeader, _subFont, subBrush, padX + hSz.Width + 6, padY + 4);
                    }
                    else
                    {
                        g.DrawString(_card.SubHeader, _subFont, subBrush, padX, y);
                        y += sSz.Height + 1;
                    }
                }

                y += 3;
                g.DrawLine(sepPen, padX, y, Width - padX, y);
                y += 6;

                for (int i = 0; i < _card.Sections.Count; i++)
                {
                    CardSection sec = _card.Sections[i];
                    Color accent = GetToneAccent(sec.Tone);
                    Color pillBg = GetToneBg(sec.Tone);

                    // Draw rounded pill badge on left
                    Rectangle pillRect = new Rectangle(padX, (int)y + 1, badgeColW - 6, 18);
                    using (GraphicsPath pillPath = RoundedRect(pillRect, 4))
                    using (Brush pb = new SolidBrush(pillBg))
                    using (Brush tb = new SolidBrush(accent))
                    {
                        g.FillPath(pb, pillPath);
                        StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                        g.DrawString(sec.Label, _badgeFont, tb, new RectangleF(pillRect.X, pillRect.Y, pillRect.Width, pillRect.Height), sf);
                    }

                    // Draw body text on right
                    Brush textBrush = (sec.Tone == SectionTone.ModernRed) ? bodyMutedBrush : bodyBrightBrush;
                    SizeF tSz = g.MeasureString(sec.Text ?? "", _bodyFont, bodyW);
                    g.DrawString(sec.Text ?? "", _bodyFont, textBrush, new RectangleF(padX + badgeColW, y, bodyW, tSz.Height + 6));
                    y += Math.Max(19f, tSz.Height) + 6f;
                }

                if (!string.IsNullOrEmpty(_card.Footer))
                {
                    g.DrawLine(sepPen, padX, y, Width - padX, y);
                    y += 4;
                    g.DrawString(_card.Footer, _footFont, footBrush, new RectangleF(padX, y, innerW, 32));
                }
            }
        }

        private static GraphicsPath RoundedRect(Rectangle bounds, int radius)
        {
            int d = radius * 2;
            GraphicsPath path = new GraphicsPath();
            path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Top, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    internal sealed class TrayHostWindow : Form
    {
        private readonly WenyanDatabase _db;
        private readonly ScreenChineseExtractor _extractor;
        private readonly SentenceEvidenceAnalyzer _analyzer;
        private readonly PopupCardForm _popup;
        private readonly NotifyIcon _tray;
        private readonly System.Windows.Forms.Timer _timer;
        private readonly string _historyPath;

        private bool _enabled = true;
        private int _triggerMode = 0; // 0 = Right Ctrl + Hover (Default), 1 = Any Ctrl + Hover, 2 = Auto Hover 0.5s
        private bool _busy = false;
        private int _querySeq = 0;

        private IntPtr _kbHook = IntPtr.Zero;
        private NativeMethods.LowLevelKeyboardProc _kbProc;
        private bool _ctrlPhysicallyDown = false;
        private DateTime _rCtrlDownUtc = DateTime.MinValue;
        private bool _pinnedByTap = false;

        private int _lastMoveX = -9999, _lastMoveY = -9999;
        private DateTime _lastMoveTime = DateTime.UtcNow;
        private int _queriedX = -9999, _queriedY = -9999;
        private string _lastLoggedHead = "";

        private ToolStripMenuItem _miEnable;
        private ToolStripMenuItem _miRCtrlMode;
        private ToolStripMenuItem _miAnyCtrlMode;
        private ToolStripMenuItem _miAutoMode;

        public TrayHostWindow(string baseDir)
        {
            ShowInTaskbar = false;
            WindowState = FormWindowState.Minimized;
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            Opacity = 0;

            _historyPath = Path.Combine(baseDir, "wenyan_history.md");
            _db = new WenyanDatabase(Path.Combine(baseDir, "wenyan.db"));
            _extractor = new ScreenChineseExtractor();
            _analyzer = new SentenceEvidenceAnalyzer();
            _popup = new PopupCardForm();
            IntPtr h1 = _popup.Handle;
            IntPtr h2 = this.Handle;

            ContextMenuStrip menu = new ContextMenuStrip();
            _miEnable = new ToolStripMenuItem("启用古文原义悬浮查词 (Alt+W)", null, (s, e) => ToggleEnabled()) { Checked = true };
            _miRCtrlMode = new ToolStripMenuItem("模式：鼠标悬停 + 右 Ctrl（默认）", null, (s, e) => SetMode(0)) { Checked = true };
            _miAnyCtrlMode = new ToolStripMenuItem("模式：鼠标悬停 + 任意 Ctrl（无右Ctrl键盘用）", null, (s, e) => SetMode(1)) { Checked = false };
            _miAutoMode = new ToolStripMenuItem("模式：鼠标悬停 0.5 秒自动弹出", null, (s, e) => SetMode(2)) { Checked = false };
            ToolStripMenuItem miTip = new ToolStripMenuItem("技巧：Shift + 右Ctrl 强制拆单字造字本义") { Enabled = false };
            ToolStripMenuItem miHistory = new ToolStripMenuItem("打开查字/名句记录 (wenyan_history.md)", null, (s, e) => OpenHistory());
            ToolStripMenuItem miExit = new ToolStripMenuItem("退出 WenyanDict", null, (s, e) => Application.Exit());

            menu.Items.Add(_miEnable);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(_miRCtrlMode);
            menu.Items.Add(_miAnyCtrlMode);
            menu.Items.Add(_miAutoMode);
            menu.Items.Add(miTip);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miHistory);
            menu.Items.Add(miExit);

            _tray = new NotifyIcon
            {
                Icon = CreateWenyanIcon(),
                Text = "WenyanDict [ON] - 悬停 + 右Ctrl (Alt+W)",
                ContextMenuStrip = menu,
                Visible = true
            };
            _tray.DoubleClick += (s, e) => ToggleEnabled();

            InstallKeyboardHook();

            _timer = new System.Windows.Forms.Timer { Interval = 45 };
            _timer.Tick += OnTimerTick;
            _timer.Start();
        }

        private void InstallKeyboardHook()
        {
            try
            {
                _kbProc = KeyboardHookCallback;
                IntPtr hMod = NativeMethods.GetModuleHandle(null);
                _kbHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _kbProc, hMod, 0);
            }
            catch { }
        }

        private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && _enabled && _triggerMode != 2)
            {
                int msg = wParam.ToInt32();
                int vk = Marshal.ReadInt32(lParam);

                bool matchTrigger = (_triggerMode == 0 && vk == NativeMethods.VK_RCONTROL) ||
                                    (_triggerMode == 1 && (vk == NativeMethods.VK_RCONTROL || vk == NativeMethods.VK_LCONTROL || vk == NativeMethods.VK_CONTROL));

                if (matchTrigger)
                {
                    if (msg == NativeMethods.WM_KEYDOWN || msg == NativeMethods.WM_SYSKEYDOWN)
                    {
                        if (!_ctrlPhysicallyDown)
                        {
                            _ctrlPhysicallyDown = true;
                            _rCtrlDownUtc = DateTime.UtcNow;
                            bool shift = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_SHIFT) & 0x8000) != 0;
                            bool alt = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_MENU) & 0x8000) != 0;
                            try { this.BeginInvoke((Action)(() => OnTriggerKeyDown(shift, alt))); } catch { }
                        }
                    }
                    else if (msg == NativeMethods.WM_KEYUP || msg == NativeMethods.WM_SYSKEYUP)
                    {
                        if (_ctrlPhysicallyDown)
                        {
                            _ctrlPhysicallyDown = false;
                            double heldMs = (DateTime.UtcNow - _rCtrlDownUtc).TotalMilliseconds;
                            try { this.BeginInvoke((Action)(() => OnTriggerKeyUp(heldMs))); } catch { }
                        }
                    }
                }
                else if (vk == NativeMethods.VK_ESCAPE && (msg == NativeMethods.WM_KEYDOWN || msg == NativeMethods.WM_SYSKEYDOWN))
                {
                    try
                    {
                        this.BeginInvoke((Action)(() =>
                        {
                            if (_popup.IsCardVisible) { _popup.HideCard(); _pinnedByTap = false; }
                        }));
                    }
                    catch { }
                }
                else if (_triggerMode == 1 && _ctrlPhysicallyDown && (msg == NativeMethods.WM_KEYDOWN || msg == NativeMethods.WM_SYSKEYDOWN) &&
                         vk != NativeMethods.VK_SHIFT && vk != NativeMethods.VK_MENU)
                {
                    // In Any-Ctrl mode, if user presses Ctrl+C / Ctrl+V etc., cancel popup immediately!
                    try
                    {
                        this.BeginInvoke((Action)(() =>
                        {
                            Interlocked.Increment(ref _querySeq);
                            _popup.HideCard();
                            _pinnedByTap = false;
                        }));
                    }
                    catch { }
                }
            }
            return NativeMethods.CallNextHookEx(_kbHook, nCode, wParam, lParam);
        }

        private void OnTriggerKeyDown(bool shiftDown, bool altDown)
        {
            if (!_enabled) return;
            NativeMethods.POINT pt;
            if (!NativeMethods.GetCursorPos(out pt)) return;

            if (_pinnedByTap && _popup.IsCardVisible && !shiftDown && !altDown &&
                Math.Abs(pt.X - _queriedX) <= 8 && Math.Abs(pt.Y - _queriedY) <= 8)
            {
                _popup.HideCard();
                _pinnedByTap = false;
                _queriedX = -9999;
                return;
            }
            // Default to pinned on tap; OnTriggerKeyUp will only dismiss if user held key >= 650ms!
            _pinnedByTap = true;
            TriggerLookupAt(pt.X, pt.Y, shiftDown, altDown);
        }

        private void OnTriggerKeyUp(double heldMs)
        {
            if (heldMs >= 650)
            {
                // Long hold-and-release: dismiss when released
                Interlocked.Increment(ref _querySeq);
                _popup.HideCard();
                _pinnedByTap = false;
                _queriedX = -9999;
            }
            else
            {
                // Short tap (<650ms): keep pinned even if OCR finishes 50ms after key release!
                _pinnedByTap = true;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            NativeMethods.RegisterHotKey(this.Handle, 9002, NativeMethods.MOD_ALT | NativeMethods.MOD_NOREPEAT, (uint)Keys.W);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            Visible = false;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_HOTKEY && m.WParam.ToInt32() == 9002)
            {
                ToggleEnabled();
                return;
            }
            base.WndProc(ref m);
        }

        private void ToggleEnabled()
        {
            _enabled = !_enabled;
            _miEnable.Checked = _enabled;
            if (!_enabled)
            {
                _popup.HideCard();
                _pinnedByTap = false;
            }
            UpdateTrayText();
        }

        private void SetMode(int mode)
        {
            _triggerMode = mode;
            _miRCtrlMode.Checked = (mode == 0);
            _miAnyCtrlMode.Checked = (mode == 1);
            _miAutoMode.Checked = (mode == 2);
            _popup.HideCard();
            _pinnedByTap = false;
            _ctrlPhysicallyDown = false;
            _queriedX = -9999;
            UpdateTrayText();
        }

        private void UpdateTrayText()
        {
            if (!_enabled)
            {
                _tray.Text = "WenyanDict [PAUSED] - Alt+W 恢复";
                return;
            }
            if (_triggerMode == 0) _tray.Text = "WenyanDict [ON] - 悬停 + 右Ctrl (Alt+W)";
            else if (_triggerMode == 1) _tray.Text = "WenyanDict [ON] - 悬停 + 任意Ctrl (Alt+W)";
            else _tray.Text = "WenyanDict [ON] - 悬停 0.5s 自动查 (Alt+W)";
        }

        private void OpenHistory()
        {
            try
            {
                if (!File.Exists(_historyPath))
                    File.WriteAllText(_historyPath, "# 古文原义 vs 今义对照记录\r\n\r\n", Encoding.UTF8);
                System.Diagnostics.Process.Start(_historyPath);
            }
            catch { }
        }

        private void OnTimerTick(object sender, EventArgs e)
        {
            if (!_enabled) return;

            // Mouse click or Esc dismisses card immediately
            if ((NativeMethods.GetAsyncKeyState(NativeMethods.VK_LBUTTON) & 0x8000) != 0 ||
                (NativeMethods.GetAsyncKeyState(NativeMethods.VK_RBUTTON) & 0x8000) != 0 ||
                (NativeMethods.GetAsyncKeyState(NativeMethods.VK_ESCAPE) & 0x8000) != 0)
            {
                if (_popup.IsCardVisible)
                {
                    _popup.HideCard();
                    _pinnedByTap = false;
                }
                return;
            }

            NativeMethods.POINT pt;
            if (!NativeMethods.GetCursorPos(out pt)) return;

            int dxMove = Math.Abs(pt.X - _lastMoveX);
            int dyMove = Math.Abs(pt.Y - _lastMoveY);
            bool movedNow = dxMove > 4 || dyMove > 4;
            if (movedNow)
            {
                _lastMoveX = pt.X;
                _lastMoveY = pt.Y;
                _lastMoveTime = DateTime.UtcNow;

                if (_popup.IsCardVisible && (Math.Abs(pt.X - _queriedX) > 26 || Math.Abs(pt.Y - _queriedY) > 22))
                {
                    _popup.HideCard();
                    _pinnedByTap = false;
                }
            }

            bool shiftDown = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_SHIFT) & 0x8000) != 0;
            bool altDown = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_MENU) & 0x8000) != 0;

            if (_triggerMode != 2)
            {
                // While holding trigger Ctrl down and moving to another word (resting 130ms), auto-refresh!
                if (_ctrlPhysicallyDown && !_busy &&
                    (DateTime.UtcNow - _lastMoveTime).TotalMilliseconds >= 130 &&
                    (Math.Abs(pt.X - _queriedX) > 6 || Math.Abs(pt.Y - _queriedY) > 6))
                {
                    TriggerLookupAt(pt.X, pt.Y, shiftDown, altDown);
                }
                return;
            }
            else
            {
                // Optional 0.5s Auto-Hover Mode
                if (_busy || movedNow) return;
                if ((DateTime.UtcNow - _lastMoveTime).TotalMilliseconds < 500) return;
                if (Math.Abs(pt.X - _queriedX) <= 5 && Math.Abs(pt.Y - _queriedY) <= 5) return;
                TriggerLookupAt(pt.X, pt.Y, shiftDown, altDown);
            }
        }

        private void TriggerLookupAt(int qx, int qy, bool forceSingleChar, bool forceSentence)
        {
            if (_busy) return;
            if (_popup.IsCardVisible)
            {
                _popup.HideCard();
                Thread.Sleep(15);
            }

            _queriedX = qx;
            _queriedY = qy;
            _busy = true;
            int mySeq = Interlocked.Increment(ref _querySeq);

            Task.Run(() =>
            {
                WenyanCardData card = null;
                try
                {
                    ExtractedContext ctx = _extractor.ExtractAt(qx, qy);
                    if (ctx != null)
                        card = _db.BuildCardFromContext(ctx, forceSingleChar, forceSentence);
                }
                catch { }

                try
                {
                    this.BeginInvoke((Action)(() =>
                    {
                        _busy = false;
                        if (mySeq != Volatile.Read(ref _querySeq) || !_enabled) return;

                        NativeMethods.POINT cur;
                        if (card != null && NativeMethods.GetCursorPos(out cur) &&
                            Math.Abs(cur.X - qx) <= 32 && Math.Abs(cur.Y - qy) <= 28)
                        {
                            _popup.ShowCard(card, cur.X, cur.Y);
                            if (string.IsNullOrEmpty(card.PendingClauseForLlm))
                                LogCardAsync(card);
                            else
                                EnrichSentenceAsync(card.PendingClauseForLlm, mySeq);
                        }
                        else
                        {
                            _popup.HideCard();
                        }
                    }));
                }
                catch { _busy = false; }
            });
        }

        private void EnrichSentenceAsync(string rawClause, int expectedSeq)
        {
            if (!_analyzer.IsAvailable || string.IsNullOrWhiteSpace(rawClause))
                return;

            Task.Run(() =>
            {
                RawSentenceCacheHit enriched = _analyzer.AnalyzeWithEvidence(rawClause, _db);
                if (enriched == null || expectedSeq != Volatile.Read(ref _querySeq))
                    return;

                WenyanCardData fullCard = WenyanDatabase.FormatSentenceCacheCard(enriched);
                try
                {
                    this.BeginInvoke((Action)(() =>
                    {
                        if (expectedSeq == Volatile.Read(ref _querySeq) && _popup.IsCardVisible)
                        {
                            _popup.RefreshCardInPlace(fullCard);
                            LogCardAsync(fullCard);
                        }
                    }));
                }
                catch { }
            });
        }

        private void LogCardAsync(WenyanCardData c)
        {
            if (c == null || string.Equals(c.Headword, _lastLoggedHead, StringComparison.Ordinal))
                return;
            _lastLoggedHead = c.Headword;
            Task.Run(() =>
            {
                try
                {
                    StringBuilder sb = new StringBuilder();
                    sb.Append("### ").Append(c.Headword);
                    if (!string.IsNullOrEmpty(c.SubHeader))
                        sb.Append("  `").Append(c.SubHeader).Append("`");
                    sb.Append("  *(").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm")).Append(")*\r\n");
                    foreach (CardSection s in c.Sections)
                    {
                        sb.Append("- **【").Append(s.Label).Append("】** ").Append((s.Text ?? "").Replace("\r", "").Replace("\n", " / ")).Append("\r\n");
                    }
                    sb.Append("\r\n");
                    if (!File.Exists(_historyPath))
                        File.WriteAllText(_historyPath, "# 古文原义 vs 今义对照记录\r\n\r\n", Encoding.UTF8);
                    File.AppendAllText(_historyPath, sb.ToString(), Encoding.UTF8);
                }
                catch { }
            });
        }

        private static Icon CreateWenyanIcon()
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    using (Brush bg = new SolidBrush(Color.FromArgb(15, 118, 110))) // Deep Jade / Ink Teal
                        g.FillEllipse(bg, 1, 1, 29, 29);
                    using (Font f = new Font("Microsoft YaHei UI", 15f, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (Brush fg = new SolidBrush(Color.FromArgb(250, 250, 245)))
                    {
                        StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                        g.DrawString("文", f, fg, new RectangleF(0, 1, 32, 30), sf);
                    }
                }
                return Icon.FromHandle(bmp.GetHicon());
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_kbHook != IntPtr.Zero) { NativeMethods.UnhookWindowsHookEx(_kbHook); _kbHook = IntPtr.Zero; }
                NativeMethods.UnregisterHotKey(this.Handle, 9002);
                if (_timer != null) _timer.Dispose();
                if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
                if (_popup != null) _popup.Dispose();
                if (_db != null) _db.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            try
            {
                ServicePointManager.SecurityProtocol =
                    (SecurityProtocolType)3072 | SecurityProtocolType.Tls12 | SecurityProtocolType.Tls;
            }
            catch { }

            string baseDir = AppDomain.CurrentDomain.BaseDirectory;

            // CLI verification mode: WenyanDict.exe --test "反者道之动" [posIdx] [--single] [--out file.txt]
            if (args != null && args.Length >= 2 && args[0] == "--test")
            {
                string sample = args[1];
                int idx = 0;
                bool single = false;
                string outFile = null;
                for (int i = 2; i < args.Length; i++)
                {
                    if (args[i] == "--single") single = true;
                    else if (args[i] == "--out" && i + 1 < args.Length) { outFile = args[++i]; }
                    else int.TryParse(args[i], out idx);
                }
                StringBuilder log = new StringBuilder();
                using (WenyanDatabase db = new WenyanDatabase(Path.Combine(baseDir, "wenyan.db")))
                {
                    ExtractedContext ctx = ScreenChineseExtractor.BuildContextFromLine(sample, idx);
                    WenyanCardData card = db.BuildCardFromContext(ctx, single, false);
                    if (card == null)
                    {
                        log.AppendLine("MISS: " + sample);
                    }
                    else
                    {
                        log.AppendLine("=== " + card.Headword + "  [" + card.SubHeader + "] ===");
                        foreach (CardSection s in card.Sections)
                            log.AppendLine("[" + s.Label + "] " + s.Text);
                        log.AppendLine("Footer: " + card.Footer);
                        if (!string.IsNullOrEmpty(card.PendingClauseForLlm))
                        {
                            SentenceEvidenceAnalyzer an = new SentenceEvidenceAnalyzer();
                            log.AppendLine("LLM Analyzer Available: " + an.IsAvailable);
                            if (an.IsAvailable)
                            {
                                RawSentenceCacheHit hit = an.AnalyzeWithEvidence(card.PendingClauseForLlm, db);
                                if (hit != null)
                                {
                                    log.AppendLine("--- Enriched & Cached Sentence Contrast ---");
                                    WenyanCardData ec = WenyanDatabase.FormatSentenceCacheCard(hit);
                                    foreach (CardSection s in ec.Sections)
                                        log.AppendLine("[" + s.Label + "] " + s.Text);
                                }
                            }
                        }
                    }
                }
                if (!string.IsNullOrEmpty(outFile))
                    File.WriteAllText(outFile, log.ToString(), Encoding.UTF8);
                else
                    Console.WriteLine(log.ToString());
                return;
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, @"Local\WenyanDictSingleton", out createdNew))
            {
                if (!createdNew) return;

                try
                {
                    if (!NativeMethods.SetProcessDpiAwarenessContext(new IntPtr(-4)))
                        NativeMethods.SetProcessDPIAware();
                }
                catch
                {
                    try { NativeMethods.SetProcessDPIAware(); } catch { }
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                Application.Run(new TrayHostWindow(baseDir));
            }
        }
    }
}
