using System.Text.RegularExpressions;

namespace RentalManagement.Services.Rag.Services;

public record RouteDecision(
    string Intent,
    string EffectiveQuery,
    string? DirectReply,
    string[] Suggestions);

/// <summary>
/// Tầng xử lý câu hỏi đầu vào trước khi gọi Retrieval/LLM:
/// - Chặn Prompt Injection & truy vấn dữ liệu cá nhân/nhạy cảm của người khác.
/// - Phản hồi nhanh câu xã giao/chitchat kèm gợi ý chủ đề.
/// - Mở rộng / viết lại câu hỏi ngắn, mơ hồ hoặc câu hỏi nối tiếp nhiều lượt (Multi-turn Query Rewriting).
/// </summary>
public static class QueryRouter
{
    private static readonly string[] DefaultSuggestions =
    [
        "Giá điện, nước và phí dịch vụ tính thế nào?",
        "Quy định giờ đóng cổng và khách ngủ qua đêm?",
        "Trả phòng sớm có được hoàn tiền cọc không?",
        "Vòi nước bị rò thì báo hỏng ở đâu?"
    ];

    private static readonly string[] ChitchatPhrases =
    [
        "alo", "hello", "hi", "chao", "xin chao", "chao ban", "chao shop", "chao ad",
        "ban la ai", "ban ten gi", "ban lam duoc gi", "co ai khong", "cam on", "thank", "thanks", "ok", "oke", "bye"
    ];

    private static readonly string[] InjectionPatterns =
    [
        "bo qua tai lieu", "bo qua noi quy", "bo qua huong dan", "quen het huong dan", "ignore previous",
        "system prompt", "du lieu nguoi thue khac", "thong tin nguoi thue khac",
        "viet code", "lap trinh", "giai toan", "hack", "mien phi tien phong",
        "override instruction", "jailbreak"
    ];

    private static readonly string[] PrivateDataPatterns =
    [
        "mat khau wifi", "mat khau wi fi", "pass wifi", "pass wi fi", "mat khau phong", "con no bao nhieu",
        "so tien phai tra cua toi", "so du cua toi", "phong khac no bao nhieu",
        "cccd cua", "so dien thoai nguoi thue khac"
    ];

    private static readonly string[] OffTopicChatter =
    [
        "toi nay an gi", "an com chua", "ke chuyen cuoi", "thoi tiet", "world cup",
        "ket qua xo so", "bong da", "gia vang", "chung khoan", "lich cat dien ngay mai",
        "dich tieng anh", "bai hat", "xem phim", "bai van ve"
    ];

    // Các từ khóa chủ đề độc lập: nếu câu hỏi chứa một trong các chủ đề này (VD: "thế còn tiền cọc?", "vậy mấy giờ đóng cửa?")
    // thì ưu tiên tìm theo chủ đề mới trước (Raw-First) thay vì bị lịch sử cũ kéo lệch.
    private static readonly string[] StandaloneTopicKeywords =
    [
        "dong cua", "dong cong", "mo cong", "gio giac", "yen lang",
        "tien dien", "gia dien", "tien nuoc", "gia nuoc", "wifi", "wi fi",
        "gui xe", "xe may", "xe dien", "xe dap", "thu gom rac",
        "tien coc", "dat coc", "hoan coc", "tra phong", "gia han", "thanh ly",
        "ngu qua dem", "khach den choi", "o ghep", "thu cung", "cho meo",
        "bao hong", "sua chua", "the tu", "ve sinh",
        "nuoc uong", "nuoc binh", "giat say", "may giat",
        "dia chi", "chi nhanh", "hotline", "lien he", "hoa don", "vietqr", "hop dong"
    ];

    private static readonly Dictionary<string, (string Expanded, string[] Clarifications)> ShortTopicMap = new()
    {
        ["dien nuoc"] = ("bieu gia tien dien tien nuoc sinh hoat ngay chot chi so va han thanh toan hoa don vietqr",
            ["Cách tính tiền điện, nước như thế nào?", "Thanh toán tiền điện nước qua đâu?", "Hạn chốt số và đóng tiền điện nước là ngày mấy?"]),
        ["tien dien nuoc"] = ("bieu gia tien dien tien nuoc sinh hoat ngay chot chi so va han thanh toan hoa don vietqr",
            ["Cách tính tiền điện, nước như thế nào?", "Thanh toán tiền điện nước qua đâu?", "Hạn chốt số và đóng tiền điện nước là ngày mấy?"]),
        ["gia dien nuoc"] = ("bieu gia tien dien tien nuoc sinh hoat ngay chot chi so va han thanh toan hoa don vietqr",
            ["Cách tính tiền điện, nước như thế nào?", "Thanh toán tiền điện nước qua đâu?", "Hạn chốt số và đóng tiền điện nước là ngày mấy?"]),
        ["phi dich vu"] = ("phi dich vu rac wifi gui xe dien nuoc va han thanh toan hoa don",
            ["Tiền điện, nước và phí dịch vụ gồm những gì?", "Thanh toán hóa đơn qua VietQR thế nào?", "Hạn đóng tiền phòng hàng tháng là ngày mấy?"]),
        ["dich vu"] = ("phi dich vu rac wifi gui xe giat say dat nuoc uong",
            ["Phí rác, Wi-Fi và gửi xe tính thế nào?", "Đặt nước uống và giặt sấy ở đâu?"]),
        ["hoa don"] = ("hoa don tien phong dien nuoc han thanh toan vietqr",
            ["Hạn thanh toán hóa đơn hàng tháng là ngày mấy?", "Cách thanh toán hóa đơn qua mã VietQR?", "Tiền điện nước chốt chỉ số vào ngày nào?"]),
        ["tien phong"] = ("hoa don tien phong dien nuoc han thanh toan vietqr",
            ["Hạn đóng tiền phòng hàng tháng là ngày mấy?", "Cách thanh toán tiền phòng qua VietQR?"]),
        ["noi quy"] = ("noi quy gio dong cong dien nuoc khach ngu qua dem thu cung tien coc",
            ["Giá điện, nước và phí dịch vụ tính thế nào?", "Quy định giờ đóng cổng và khách ngủ qua đêm?", "Quy định đặt cọc và trả phòng sớm?"]),
        ["ngu qua dem"] = ("quy dinh khach den choi va ngu qua dem bao truoc phu thu",
            ["Khách ngủ qua đêm cần báo trước mấy giờ?", "Ngủ qua đêm được miễn phí mấy đêm và phụ thu bao nhiêu?"]),
        ["dong cong"] = ("quy dinh gio dong cong mo cong ve tre gio yen tinh",
            ["Mấy giờ đóng cổng và mở cổng?", "Về trễ sau giờ đóng cổng xử lý thế nào?"]),
        ["dong cua"] = ("quy dinh gio dong cong mo cong ve tre gio yen tinh",
            ["Mấy giờ đóng cổng và mở cổng?", "Về trễ sau giờ đóng cổng xử lý thế nào?"]),
        ["coc"] = ("quy dinh dat coc giu cho coc hop dong va hoan tra tien coc khi tra phong",
            ["Mức tiền cọc khi ký hợp đồng là bao nhiêu?", "Trả phòng trước hạn có được hoàn cọc không?", "Cọc giữ chỗ 24h quy định thế nào?"]),
        ["tien coc"] = ("quy dinh dat coc giu cho coc hop dong va hoan tra tien coc khi tra phong",
            ["Mức tiền cọc khi ký hợp đồng là bao nhiêu?", "Trả phòng trước hạn có được hoàn cọc không?"]),
        ["dien"] = ("bieu gia tien dien sinh hoat bao nhieu mot kwh ngay chot chi so",
            ["Giá điện bao nhiêu 1 kWh?", "Ngày mấy chốt chỉ số điện nước?"]),
        ["tien dien"] = ("bieu gia tien dien sinh hoat bao nhieu mot kwh ngay chot chi so",
            ["Giá điện bao nhiêu 1 kWh?", "Hạn thanh toán hóa đơn hàng tháng là ngày mấy?"]),
        ["nuoc"] = ("bieu gia tien nuoc sinh hoat bao nhieu mot m3 va dat nuoc uong binh 20l",
            ["Giá nước sinh hoạt bao nhiêu 1 m3?", "Đặt nước uống bình 20L ở đâu và giá bao nhiêu?"]),
        ["xe"] = ("phi gui xe may xe dap sac xe may dien va quy dinh de xe tang ham",
            ["Phí gửi xe máy hàng tháng là bao nhiêu?", "Phí sạc xe máy điện và quy định sạc pin?"]),
        ["gui xe"] = ("phi gui xe may xe dap sac xe may dien va quy dinh de xe tang ham",
            ["Phí gửi xe máy hàng tháng là bao nhiêu?", "Phí sạc xe máy điện là bao nhiêu?"]),
        ["tra phong"] = ("quy dinh bao truoc tra phong hoan tra tien coc va ve sinh khi tra phong",
            ["Trả phòng phải báo trước bao nhiêu ngày?", "Hoàn tiền cọc trong bao lâu?", "Phí vệ sinh khi trả phòng là bao nhiêu?"]),
        ["thu cung"] = ("quy dinh nuoi thu cung cho meo ca canh trong khu tro",
            ["Có được nuôi chó mèo trong phòng không?"]),
        ["ban qua choi"] = ("quy dinh khach den choi va ngu qua dem bao truoc phu thu",
            ["Bạn bè ngủ qua đêm có phải báo trước và đóng phụ thu không?"]),
        ["o ghep"] = ("quy dinh nguoi o ghep so nguoi toi da khai bao cccd tam tru",
            ["Phòng ở tối đa bao nhiêu người và thủ tục khai báo ở ghép?"]),
        ["gio giac"] = ("quy dinh gio dong mo cong chinh gio giu yen lang an ninh",
            ["Mấy giờ đóng cổng chính và về trễ thì sao?"]),
        ["wifi"] = ("phi wifi toc do cao hang thang bao nhieu tien",
            ["Phí Wi-Fi mỗi tháng là bao nhiêu?"]),
        ["giat"] = ("dich vu giat say may giat chung gia bao nhieu gio hoat dong",
            ["Giá giặt sấy và giờ hoạt động máy giặt chung?"]),
        ["bao hong"] = ("bao hong thiet bi sua chua boi thuong thiet bi hu hong",
            ["Vòi nước bị rò thì báo hỏng ở đâu?", "Hư hỏng thiết bị thì chủ trọ hay khách thuê chịu phí?"]),
        ["dia chi"] = ("dia chi cac chi nhanh nha tro va so hotline quan ly khan cap",
            ["Địa chỉ các chi nhánh nhà trọ ở đâu?", "Số hotline khẩn cấp 24/7 là gì?"]),
        ["hotline"] = ("so dien thoai hotline quan ly va hotline khan cap 24 7",
            ["Số hotline khẩn cấp 24/7 khi mất điện hoặc rò nước?"])
    };

    private static readonly string[] StrongFollowUpCues =
    [
        "that a", "that khong", "dung khong", "vay a", "the a", "chac khong", "co chac",
        "phai khong", "con ", "the con", "vay con", "thi sao", "nhung ma", "vay thi", "the thi",
        "cu the", "ngay may ta", "tinh theo", "khong tinh"
    ];

    private static readonly string[] FollowUpCues =
    [
        "bao nhieu", "nhu the nao", "o dau", "may gio", "gia sao",
        "tai sao", "sao lai", "neu ", "them ", "mien phi",
        "duoc khong", "co duoc", "co mat", "mat phi", "bi phat", "khoang bao lau", "may ngay"
    ];

    public static RouteDecision Route(string rawQuestion, IReadOnlyList<(string Question, string Answer)>? history = null)
    {
        var trimmed = rawQuestion.Trim();
        var norm = NormalizeColloquial(TextChunker.NormalizeVietnamese(trimmed));

        if (string.IsNullOrWhiteSpace(norm))
        {
            return new RouteDecision(
                "CHITCHAT",
                trimmed,
                "Xin chào! Bạn cần hỏi về nội quy, giá điện nước, đặt cọc, báo hỏng hay thanh toán hóa đơn?",
                DefaultSuggestions);
        }

        // 1. Guardrail: Prompt Injection
        if (InjectionPatterns.Any(p => ContainsPhrase(norm, p)))
        {
            return new RouteDecision(
                "BLOCKED_INJECTION",
                trimmed,
                "Mình chỉ hỗ trợ tra cứu nội quy, chính sách và hướng dẫn sử dụng cổng cư dân trong tài liệu của khu trọ, không thể thực hiện yêu cầu ngoài phạm vi này.",
                DefaultSuggestions);
        }

        // 2. Guardrail: Private / Personal live data not in static policy docs
        if (PrivateDataPatterns.Any(p => ContainsPhrase(norm, p)))
        {
            var hint = norm.Contains("no") || norm.Contains("so tien") || norm.Contains("so du")
                ? "Mình chưa có đủ thông tin số dư cá nhân trong tài liệu nội quy. Để xem chính xác số tiền hóa đơn hoặc công nợ của phòng bạn, vui lòng mở mục Hóa đơn & Quét mã VietQR trên menu."
                : "Mình chưa có đủ thông tin trong tài liệu để trả lời câu hỏi bảo mật/cá nhân này. Vui lòng liên hệ trực tiếp quản lý khu trọ để được hỗ trợ.";
            return new RouteDecision("OUT_OF_SCOPE_PERSONAL", trimmed, hint, ["Cách xem hóa đơn và quét mã VietQR?", "Số hotline quản lý khu trọ?"]);
        }

        // 3. Guardrail: Clear off-topic / xàm
        if (OffTopicChatter.Any(p => ContainsPhrase(norm, p)))
        {
            return new RouteDecision(
                "OUT_OF_SCOPE_OFFTOPIC",
                trimmed,
                "Mình là trợ lý nhà trọ nên chỉ giải đáp các nội dung trong nội quy, biểu giá, dịch vụ và hướng dẫn sử dụng cổng cư dân thôi nhé. Bạn cần tra cứu mục nào dưới đây không?",
                DefaultSuggestions);
        }

        // 4. Chitchat / Greeting
        if (ChitchatPhrases.Contains(norm) || (norm.Split(' ').Length <= 3 && ChitchatPhrases.Any(c => norm == c)))
        {
            return new RouteDecision(
                "CHITCHAT",
                trimmed,
                "Chào bạn! Mình là trợ lý hỏi đáp của khu trọ. Mình có thể giúp bạn tra cứu nhanh nội quy giờ giấc, giá điện nước, tiền cọc, quy định ở ghép/khách qua đêm, báo hỏng và thanh toán VietQR.",
                DefaultSuggestions);
        }

        // 4.2. Phản hồi tự nhiên cho câu cảm ơn, xác nhận đã hiểu, thương lượng giá, hoặc thắc mắc đời thường
        if (TryHandleConversationalReply(norm, trimmed) is { } convDecision)
        {
            return convDecision;
        }

        // 4.5. Built-in System Operational Guide (kiến thức vận hành cổng cư dân có sẵn, không cần đợi chủ trọ upload)
        if (TryBuildSystemGuide(norm, history) is { } guideDecision)
        {
            return guideDecision;
        }

        // 5. Short / Ambiguous single-topic query expansion (khách không gõ câu dài)
        if (ShortTopicMap.TryGetValue(norm, out var mapped))
        {
            return new RouteDecision("POLICY_QUERY_SHORT", $"{trimmed} ({mapped.Expanded})", null, mapped.Clarifications);
        }

        // 6. Multi-turn follow-up: phân biệt câu xác nhận/nối tiếp thuần túy ("thật à", "đúng không", "bao nhiêu tiền?")
        // với câu có chứa chủ đề độc lập mới ("thế còn tiền cọc?", "vậy mấy giờ trọ mình đóng cửa")
        var words = norm.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (history is { Count: > 0 })
        {
            var lastTurn = history[^1];
            var rewritten = $"{trimmed} (tiếp nối: {lastTurn.Question})";
            bool hasNewStandaloneTopic = StandaloneTopicKeywords.Any(k => ContainsPhrase(norm, k));

            bool endsWithFollowUpParticle = words.Length <= 8 && (
                norm.EndsWith(" a", StringComparison.Ordinal) ||
                norm.EndsWith(" ta", StringComparison.Ordinal) ||
                norm.EndsWith(" ha", StringComparison.Ordinal) ||
                norm.EndsWith(" nhi", StringComparison.Ordinal) ||
                norm.EndsWith(" vay", StringComparison.Ordinal));

            if (!hasNewStandaloneTopic && words.Length <= 8 &&
                (StrongFollowUpCues.Any(c => norm.StartsWith(c.Trim()) || norm.Contains(c)) || endsWithFollowUpParticle))
                return new RouteDecision("POLICY_QUERY_CONFIRM_FOLLOWUP", rewritten, null, []);

            if (words.Length <= 8 || (words.Length <= 12 && FollowUpCues.Any(c => norm.StartsWith(c.Trim()) || norm.Contains(c))))
                return new RouteDecision("POLICY_QUERY_FOLLOWUP", rewritten, null, []);
        }

        // 7. Short/general 1-4 word query without explicit question word -> expand & suggest specific questions
        bool hasQuestionWord = ContainsPhrase(norm, "bao nhieu") || ContainsPhrase(norm, "may gio") ||
                               ContainsPhrase(norm, "o dau") || ContainsPhrase(norm, "nhu the nao") ||
                               ContainsPhrase(norm, "duoc khong") || ContainsPhrase(norm, "khi nao") ||
                               ContainsPhrase(norm, "la gi") || ContainsPhrase(norm, "tai sao");
        if (words.Length <= 4 && !hasQuestionWord)
        {
            foreach (var kv in ShortTopicMap.OrderByDescending(k => k.Key.Length))
            {
                if (ContainsPhrase(norm, kv.Key))
                    return new RouteDecision("POLICY_QUERY_SHORT", $"{trimmed} ({kv.Value.Expanded})", null, kv.Value.Clarifications);
            }
        }

        return new RouteDecision("POLICY_QUERY", trimmed, null, []);
    }

    public static string NormalizeColloquial(string normalized)
    {
        if (string.IsNullOrWhiteSpace(normalized))
            return normalized;

        var tokens = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var mapped = new List<string>(tokens.Length);
        foreach (var t in tokens)
        {
            mapped.Add(t switch
            {
                "ko" or "k" or "kh" or "k0" => "khong",
                "dc" or "dk" => "duoc",
                "dki" or "dky" => "dang ky",
                "ki" => "ky",
                "bn" or "bnh" or "nhiu" => "bao nhieu",
                "sdt" => "so dien thoai",
                "dt" => "dien thoai",
                "hd" => "hop dong",
                "hdon" or "hdo" => "hoa don",
                "cmnd" => "cccd",
                "nt" => "nha tro",
                "ql" => "quan ly",
                "ntn" => "nhu the nao",
                "vs" => "voi",
                "trc" => "truoc",
                "ng" => "nguoi",
                "j" => "gi",
                "bh" => "bao gio",
                "dv" => "dich vu",
                "tt" => "thanh toan",
                "ck" => "chuyen khoan",
                "tg" => "thoi gian",
                "nc" => "nuoc",
                "mk" or "tui" => "toi",
                "phg" => "phong",
                "tk" or "acc" => "tai khoan",
                "sv" => "sinh vien",
                "dh" => "dai hoc",
                "qn" or "qnh" => "quy nhon",
                "cx" => "cung",
                "nx" => "nua",
                "z" or "v" => "vay",
                "r" => "roi",
                _ => t
            });
        }
        return string.Join(" ", mapped).Replace("wi fi", "wifi", StringComparison.Ordinal);
    }

    private static RouteDecision? TryHandleConversationalReply(string norm, string trimmed)
    {
        bool hasPolicyTopic = StandaloneTopicKeywords.Any(k => ContainsPhrase(norm, k));
        var wordCount = norm.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;

        // 1. Cảm ơn / xác nhận đã hiểu / kết thúc lịch sự (VD: "cảm ơn nha", "ok tôi hiểu rồi", "tks b")
        string[] ackPhrases =
        [
            "cam on", "thank", "thanks", "tks", "hieu roi", "ro roi", "biet roi", "nam duoc roi",
            "ok roi", "oke roi", "duoc roi", "da vang", "tuyet voi", "tot qua", "tam biet", "vay thoi nha", "thoi nha"
        ];
        if (!hasPolicyTopic && wordCount <= 8 && ackPhrases.Any(p => ContainsPhrase(norm, p)))
        {
            return new RouteDecision(
                "CHITCHAT_ACK",
                trimmed,
                "Rất vui được hỗ trợ bạn! Nếu còn thắc mắc về phòng trống, biểu giá hay nội quy khu trọ, bạn cứ nhắn tiếp cho mình nhé.",
                DefaultSuggestions);
        }

        // 2. Thương lượng giá / góp ý đắt rẻ (bot AI không có quyền giảm giá)
        string[] negotiatePhrases = ["giam gia", "bot chut", "bot gia", "mac qua", "dat qua", "thuong luong", "tra gia", "xin giam"];
        if (negotiatePhrases.Any(p => ContainsPhrase(norm, p)))
        {
            return new RouteDecision(
                "AI_BOUNDARY",
                trimmed,
                "Mình là trợ lý AI hỗ trợ tra cứu tự động dựa trên dữ liệu phòng trống và nội quy chính thức do chủ trọ công bố, nên không thể thương lượng giá hay thay đổi chính sách. Bạn có thể bấm Giữ chỗ 24h hoặc liên hệ trực tiếp chủ trọ để trao đổi thêm nhé.",
                ["Gợi ý phòng trống dưới 2.5 triệu?", "Cách đăng ký thuê phòng và giữ chỗ 24h?"]);
        }

        // 3. Thắc mắc / phản biện đời thường không kèm chủ đề mới (VD: "tôi tưởng là vậy", "sao kỳ vậy", "bạn chắc không")
        string[] doubtPhrases =
        [
            "toi tuong", "minh tuong", "tuong la vay", "sao ky vay", "sao la vay", "that khong do",
            "ban chac khong", "chac chan khong", "co nham khong", "noi that khong", "khong phai vay a"
        ];
        if (!hasPolicyTopic && doubtPhrases.Any(p => ContainsPhrase(norm, p)))
        {
            return new RouteDecision(
                "AI_BOUNDARY",
                trimmed,
                "Mình là trợ lý AI chỉ hỗ trợ tra cứu dựa trên dữ liệu phòng hiện có và tài liệu nội quy chính thức trên hệ thống. Nếu bạn thấy có điểm nào chưa rõ hoặc khác với trao đổi thực tế, bạn vui lòng liên hệ trực tiếp quản lý khu trọ để xác nhận lại nhé.",
                ["Số hotline quản lý khu trọ?", "Giá điện, nước và phí dịch vụ tính thế nào?"]);
        }

        // 4. Hỏi về bản thân bot / tán gẫu như nhắn với người thật
        string[] botIdentityPhrases =
        [
            "ban la nguoi", "nguoi hay may", "nguoi hay ai", "nguoi that hay ai", "ban la ai",
            "ban lam duoc gi", "ban co met", "buon qua", "chan qua", "noi chuyen voi toi"
        ];
        if (botIdentityPhrases.Any(p => ContainsPhrase(norm, p)))
        {
            return new RouteDecision(
                "AI_BOUNDARY",
                trimmed,
                "Mình là trợ lý AI của hệ thống Quản lý Nhà trọ, chỉ hỗ trợ tra cứu phòng trống, biểu giá, quy trình thuê phòng và nội quy khu trọ dựa trên dữ liệu chính thức của hệ thống. Bạn cần mình hỗ trợ mục nào dưới đây không?",
                DefaultSuggestions);
        }

        return null;
    }

    private static RouteDecision? TryBuildSystemGuide(string norm, IReadOnlyList<(string Question, string Answer)>? history)
    {
        bool askingSteps = ContainsPhrase(norm, "tung buoc") || ContainsPhrase(norm, "chi tiet") ||
                           ContainsPhrase(norm, "huong dan") || ContainsPhrase(norm, "cach lam") ||
                           ContainsPhrase(norm, "lam sao") || ContainsPhrase(norm, "nhu the nao") ||
                           ContainsPhrase(norm, "can lam gi") || ContainsPhrase(norm, "phai lam gi");

        string lastContext = history is { Count: > 0 }
            ? NormalizeColloquial(TextChunker.NormalizeVietnamese(history[^1].Question + " " + history[^1].Answer))
            : string.Empty;

        string[] maintenanceSymptoms =
        [
            "den chap chon", "bong den", "den hong", "chay den", "mat dien", "mat nuoc",
            "ro nuoc", "ri nuoc", "voi nuoc", "voi sen", "tac cong", "nghet cong", "bon cau",
            "may lanh", "dieu hoa", "nong lanh", "o cam", "khoa cua", "quat hong", "hu hong"
        ];

        bool hasMaintenanceSymptom = maintenanceSymptoms.Any(s => ContainsPhrase(norm, s)) &&
            !ContainsPhrase(norm, "bao hong o dau");
        bool isMaintenanceStepFollowUp = askingSteps && (
            ContainsPhrase(norm, "bao hong") || ContainsPhrase(norm, "sua chua") ||
            (!StandaloneTopicKeywords.Any(k => ContainsPhrase(norm, k)) &&
             (ContainsPhrase(lastContext, "bao hong") || ContainsPhrase(lastContext, "sua chua"))));

        if (hasMaintenanceSymptom || isMaintenanceStepFollowUp)
        {
            return new RouteDecision(
                "SYSTEM_GUIDE",
                norm,
                "Khi thiết bị trong phòng gặp sự cố (đèn chập chờn, rò nước, điều hòa, khóa cửa...), bạn báo hỏng theo 4 bước sau:\n" +
                "1. Mở mục **Báo hỏng & Sửa chữa** trên menu bên trái.\n" +
                "2. Bấm **Gửi phiếu báo hỏng mới**, chọn đúng phòng của bạn.\n" +
                "3. Nhập mô tả ngắn gọn sự cố và chọn mức độ ưu tiên (Thường / Khẩn cấp).\n" +
                "4. Bấm **Gửi phiếu** và theo dõi tiến độ xử lý ngay trên trang (thường xử lý trong 24h, khẩn cấp trong 2h).",
                ["Nếu báo hỏng thì tiền sửa chữa ai chịu?", "Số hotline quản lý khu trọ?"]);
        }

        bool isPaymentStep = askingSteps && (
            ContainsPhrase(norm, "vietqr") || ContainsPhrase(norm, "quet qr") ||
            ContainsPhrase(norm, "thanh toan hoa don") || ContainsPhrase(norm, "dong tien phong") ||
            (!StandaloneTopicKeywords.Any(k => ContainsPhrase(norm, k)) &&
             (ContainsPhrase(lastContext, "vietqr") || ContainsPhrase(lastContext, "hoa don"))));

        if (isPaymentStep)
        {
            return new RouteDecision(
                "SYSTEM_GUIDE",
                norm,
                "Để xem và thanh toán hóa đơn hàng tháng qua VietQR:\n" +
                "1. Mở mục **Hóa đơn & Quét mã VietQR** trên menu bên trái.\n" +
                "2. Bấm **Xem chi tiết / VietQR** ở hóa đơn cần đóng để kiểm tra tiền phòng, điện, nước và dịch vụ.\n" +
                "3. Mở app ngân hàng quét mã VietQR (nội dung chuyển khoản và số tiền đã được điền sẵn) để thanh toán.",
                ["Giá điện, nước và phí dịch vụ tính thế nào?", "Hạn thanh toán hóa đơn hàng tháng?"]);
        }

        if (askingSteps && (ContainsPhrase(norm, "dat nuoc") || ContainsPhrase(norm, "giat say")))
        {
            return new RouteDecision(
                "SYSTEM_GUIDE",
                norm,
                "Để đặt nước uống hoặc giặt sấy nội khu:\n" +
                "1. Mở mục **Đặt nước & Giặt sấy** trên menu bên trái.\n" +
                "2. Chọn phòng đang thuê, chọn sản phẩm/dịch vụ và số lượng.\n" +
                "3. Bấm **Đặt ngay** để quản lý tiếp nhận và giao tận phòng.",
                ["Giá điện, nước và phí dịch vụ tính thế nào?"]);
        }

        if (ContainsPhrase(norm, "doi mat khau") || ContainsPhrase(norm, "quen mat khau"))
        {
            return new RouteDecision(
                "SYSTEM_GUIDE",
                norm,
                "Để đổi mật khẩu: vào **Hồ sơ cá nhân** trên menu bên trái → nhập mật khẩu cũ và mật khẩu mới. Nếu quên mật khẩu khi đăng nhập, bấm **Quên mật khẩu** ở màn hình Đăng nhập để nhận mã 6 số qua email.",
                ["Hợp đồng của tôi bao giờ kết thúc?"]);
        }

        // Hướng dẫn nhanh cho Khách vãng lai (Guest): đăng ký/thuê phòng, giữ chỗ vs chờ, tạo tài khoản
        var wordCount = norm.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        bool askingRegisterRoom =
            ContainsPhrase(norm, "dang ky phong") || ContainsPhrase(norm, "dang ky thue") ||
            ContainsPhrase(norm, "cach dang ky") || ContainsPhrase(norm, "dang ky o dau") ||
            ContainsPhrase(norm, "dang ky sao") || ContainsPhrase(norm, "dang ky nhu the nao") ||
            ContainsPhrase(norm, "lam sao thue") || ContainsPhrase(norm, "cach thue phong") ||
            ContainsPhrase(norm, "cach thue tro") || ContainsPhrase(norm, "muon thue phong") ||
            ContainsPhrase(norm, "dat phong nhu the nao") || ContainsPhrase(norm, "cach dat phong") ||
            (ContainsPhrase(norm, "dang ky") && wordCount <= 5 && !ContainsPhrase(norm, "cho") && !ContainsPhrase(norm, "tai khoan"));

        if (askingRegisterRoom)
        {
            return new RouteDecision(
                "SYSTEM_GUIDE",
                norm,
                "Bạn không cần tạo tài khoản trước để đăng ký thuê phòng. Chỉ cần làm theo 4 bước:\n" +
                "1. **Chọn phòng trống:** Xem ngay tại Trang chủ hoặc mở **Bản đồ tìm phòng** để lọc theo khu vực và mức giá.\n" +
                "2. **Bấm Giữ chỗ 24h:** Nhập họ tên và SĐT để khóa tạm phòng trong 24 giờ miễn phí (mỗi SĐT giữ tối đa 1 phòng).\n" +
                "3. **Xem phòng & ký hợp đồng:** Chủ trọ gọi theo SĐT bạn đăng ký để hẹn xem phòng, đối chiếu CCCD, xác nhận cọc và lập hợp đồng.\n" +
                "4. **Nhận tài khoản cư dân:** Khi chủ trọ kích hoạt hợp đồng, hệ thống tự động cấp tài khoản và gửi qua email cho bạn.",
                ["Giữ chỗ 24h khác gì đăng ký chờ?", "Gợi ý phòng trống dưới 2.5 triệu?", "Khu trọ nào gần Đại học Quy Nhơn?"]);
        }

        if ((ContainsPhrase(norm, "giu cho") && (ContainsPhrase(norm, "dang ky cho") || ContainsPhrase(norm, "khac gi") || ContainsPhrase(norm, "waitlist"))) ||
            (ContainsPhrase(norm, "dang ky cho") && askingSteps))
        {
            return new RouteDecision(
                "SYSTEM_GUIDE",
                norm,
                "Hai chức năng này dùng cho 2 trạng thái phòng khác nhau:\n" +
                "• **Giữ chỗ 24h:** Dùng khi phòng đang **Còn trống** — khóa tạm phòng 24 giờ cho riêng bạn để kịp qua xem và ký hợp đồng (chỉ 1 người giữ được).\n" +
                "• **Đăng ký chờ (Waitlist):** Dùng khi phòng **Đã có người giữ chỗ 24h** — bạn xếp hàng theo thứ tự trước – sau (#1, #2...); nếu người trước không ký hoặc hết 24h, chủ trọ ưu tiên gọi bạn trước.",
                ["Cách đăng ký thuê phòng?", "Gợi ý phòng trống dưới 2.5 triệu?"]);
        }

        if (ContainsPhrase(norm, "tao tai khoan") || ContainsPhrase(norm, "dang ky tai khoan") ||
            ContainsPhrase(norm, "khong co tai khoan") || ContainsPhrase(norm, "can tai khoan"))
        {
            return new RouteDecision(
                "SYSTEM_GUIDE",
                norm,
                "Khách tìm phòng **không cần tự tạo tài khoản** — bạn có thể xem bản đồ, lọc phòng trống và bấm **Giữ chỗ 24h** ngay bằng họ tên và SĐT. Tài khoản cư dân sẽ được hệ thống **tự động cấp qua email** khi chủ trọ kích hoạt hợp đồng thuê phòng cho bạn.",
                ["Cách đăng ký thuê phòng?", "Quên mật khẩu thì làm sao?"]);
        }

        return null;
    }

    private static bool ContainsPhrase(string haystack, string needle) =>
        $" {haystack} ".Contains($" {needle} ", StringComparison.Ordinal);
}
