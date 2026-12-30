using System;
using System.Text.RegularExpressions;

namespace AIRail {
// Best effort only. Keep the exact preview available for review before sharing.
internal static class ChatPrivacy {
    const string Hidden = "[已隐藏]";
    static Regex Pattern(string expression) {
        return new Regex(expression,RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(500));
    }
    static readonly Regex PrivateKey=Pattern(
        @"(?is)-----BEGIN [A-Z0-9 ]{0,40}PRIVATE KEY-----.*?(?:-----END [A-Z0-9 ]{0,40}PRIVATE KEY-----|\z)");
    // A password may contain spaces, escaped quotes or newlines. Hide to the end
    // of its line, or through the closing quote if it spans multiple lines.
    static readonly Regex Credential=Pattern(
        @"(?i)(?:(?<![a-z])(?:password|passwd|pwd|(?:api|auth|access|refresh|id)?token|(?:client)?secret(?:[_ -]?key)?|api[_ -]?key|" +
        @"bearer|authorization|cookie|otp|pin[ \t]*码?|verification code|one.time (?:password|code))(?![a-z])|密码|密钥|口令|验证码|校验码|动态码)" +
        @"[""'”’]?(?:[ \t]*(?:is\b|是|为|[:=：])[ \t]*[:=：]?|\s+(?=[a-z0-9_""'“‘「『])|(?=\d{4}))\s*" +
        @"(?:""(?:\\[\s\S]|[^""\\])*(?:""|\\?\z)|'(?:\\[\s\S]|[^'\\])*(?:'|\\?\z)|“[^”]*(?:”|\z)|‘[^’]*(?:’|\z)|「[^」]*(?:」|\z)|『[^』]*(?:』|\z))?[^\r\n]*");
    static readonly Regex UrlLogin=Pattern(@"(?i)[a-z][a-z0-9+.-]{0,15}://[^/\s@]{1,512}@");
    static readonly Regex Keys=Pattern(
        @"(?:AKIA|ASIA)[A-Z0-9]{16}|(?:sk-|gh[pousr]_|github_pat_|xox[baprs]-)[a-zA-Z0-9_-]{12,}|[A-Za-z0-9_+-]{28,}|" +
        @"[A-Za-z0-9_.+-]{1,64}@[A-Za-z0-9.-]{1,253}\.[A-Za-z]{2,}");
    static readonly Regex Numbers=Pattern(
        @"(?<!\d)(?!20[0-4]\d(?:0[1-9]|1[0-2])(?:0[1-9]|[12]\d|3[01])(?:[0-2]\d[0-5]\d[0-5]\d)?(?!\d))" +
        // The time of day after a date, as in the names of photos, and colours.
        @"(?!(?<=20\d\d-?[01]\d-?[0-3]\d[-_ T])[0-2]\d[0-5]\d[0-5]\d(?!\d))(?!(?<=#)\d{6}(?![\dA-Za-z]))(?:(?:\+?86[ -]?)?1[3-9]\d[ -]?\d{4}[ -]?\d{4}|\d{4}(?:[ -]\d{4}){2,4}(?:[ -]\d{1,3})?|\d{6,}X?)(?!\d)");

    // File names and dates are not keys. Without them the paths in a handoff
    // lead nowhere, nor do long names in code. Real keys mix letters and
    // digits within a part.
    static readonly Regex Name=Pattern(@"^(?!sk-|gh[pousr]_|github_pat_|xox)(?:[A-Za-z]+|\d{1,8}|[vV]\d{1,4}|\d{1,4}[A-Za-z]{1,2})(?:[-_](?:[A-Za-z]+|\d{1,8}|[vV]\d{1,4}|\d{1,4}[A-Za-z]{1,2}))*$");

    internal static string Mask(string text) {
        if(string.IsNullOrEmpty(text))return "";
        try {
            text=PrivateKey.Replace(text,Hidden);
            text=Credential.Replace(text,Hidden);
            text=UrlLogin.Replace(text,Hidden+"@");
            text=Keys.Replace(text,m=>Name.IsMatch(m.Value)?m.Value:Hidden);
            return Numbers.Replace(text,Hidden);
        } catch(RegexMatchTimeoutException) {
            return "[脱敏超时，本条消息已隐藏]";
        }
    }

    // The next assistant has to find the file, so a date or a word such as
    // token in a path stays. Only what cannot be a mere name is hidden.
    static readonly Regex InPath=Pattern(
        @"(?:AKIA|ASIA)[A-Z0-9]{16}|(?:sk-|gh[pousr]_|github_pat_|xox[baprs]-)[a-zA-Z0-9_-]{12,}|(?<!\d)(?:1[3-9]\d{9}|\d{17}[\dXx])(?!\d)");
    internal static string MaskPath(string path) {
        try{return InPath.Replace(path??"",Hidden);}catch(RegexMatchTimeoutException){return Hidden;}
    }

#if TEST
    internal static bool Check() {
        const string kept=@"G:\a\260102展厅\token counter\IMG_1234567.png";
        if(MaskPath(kept)!=kept||MaskPath(@"G:\sk-Qx7a0123456789\13812345678.txt")!=@"G:\"+Hidden+@"\"+Hidden+".txt")return false;
        const string plain="修复 token 用量显示\r\n2026-12-26  尺寸 1200 x 2400\n    var file = @\"G:\\projects\\AI中控台\\src\\Rail.cs\";\n"+
            "H:\\out\\lobby_concept_render_final_version_20261230.png\nIMG_2026-06-29_014622_636.jpg 20261230153012.mp4 #112233 CheckFirstPaintWhenShownLater() office-lobby-render-v2-final-1080p.png";
        if(Mask(plain)!=plain||Mask(null)!="")return false;
        foreach(var input in new[]{
            "password is Qx7","密码 是：Qx7","access_token=Qx7","Authorization: Bearer Qx7",
            "clientSecret = Qx7","accessToken: \"hello\nQx7\\","验证码1234",
            "{\"api_key\": \"hello \\\"test\\\"\nQx7\"}","口令为「hello\nQx7","pwd='hello\nQx7'",
            "Cookie: a=b; s=Qx7","https://user:Qx7@localhost","Qx7@example.org",
            "sk-Qx7a0123456789","密码 20261230","#13812345678","编号 014622","XK4P9-8HT2M-Q7RWD-3NVB6-J5Qx7","github_pat_abcdefghijkl_Qx7","Qx7bcdefghijklm-0123456789-abcdefgh","-----BEGIN OPENSSH PRIVATE KEY-----\nQx7\n-----END OPENSSH PRIVATE KEY-----",
            "AKIAQX7SECRETQX7SECR","PIN 4821","验证码为 1234","电话 +86 138-0013-8000","卡号 6222 0212 3456 7890 123",
            "身份证 12345678901234567X"}) {
            var result=Mask(input);
            if(!result.Contains(Hidden)||Regex.IsMatch(result,@"(?i)Qx7|\d{3}"))return false;
        }
        return Mask("上文\n密码: 1234\n下文")=="上文\n"+Hidden+"\n下文";
    }
#endif
}
}
