(() => {
    const dialog = document.getElementById("tenantQuestionsDialog");
    if (typeof dialog?.show !== "function") return;

    const launcher = document.getElementById("tenantQuestionsLauncher");
    const toggle = document.getElementById("tenantQuestionsToggle");
    const content = document.getElementById("tenantQuestionsContent");
    const messages = document.getElementById("tenantQuestionsMessages");
    const status = document.getElementById("tenantQuestionsStatus");
    const form = content.querySelector("form");
    const input = form.querySelector("textarea");
    const send = form.querySelector('button[type="submit"]');
    const isGuestMode = dialog.dataset.guestMode === "true";
    const sessionKey = isGuestMode ? "guestRagSessionId" : "ragSessionId";
    let currentSessionId = sessionStorage.getItem(sessionKey) || "";
    let historyLoaded = false;

    function scrollToLatest() {
        messages.scrollTop = messages.scrollHeight;
    }

    function setCollapsed(collapsed) {
        content.hidden = collapsed;
        toggle.textContent = collapsed ? "+" : "−";
        toggle.setAttribute("aria-label", collapsed ? "Mở rộng" : "Thu gọn");
        toggle.setAttribute("aria-expanded", String(!collapsed));
        if (!collapsed) {
            scrollToLatest();
            input.focus();
        }
    }

    function open() {
        if (!dialog.open) dialog.show();
        launcher.hidden = true;
        setCollapsed(false);
        if (!historyLoaded) {
            historyLoaded = true;
            loadHistory();
        }
    }

    function addSourcesList(sourceTexts) {
        if (!sourceTexts || !sourceTexts.length) return;
        const list = document.createElement("ul");
        list.className = "tenant-chat-sources";
        list.setAttribute("aria-label", "Nguồn trích dẫn");
        for (const text of sourceTexts) {
            const item = document.createElement("li");
            item.textContent = text;
            list.append(item);
        }
        messages.append(list);
    }

    const starterQuestions = isGuestMode
        ? [
            "Gợi ý phòng trống dưới 2.5 triệu?",
            "Khu trọ nào gần Đại học Quy Nhơn?",
            "So sánh giá điện nước giữa các khu trọ?",
            "Quy định tiền cọc và giữ chỗ 24h?"
        ]
        : [
            "Tôi đang ở phòng nào?",
            "Mấy giờ đóng cổng?",
            "Giá điện nước tính thế nào?",
            "Quy định trả phòng và hoàn cọc?"
        ];

    function removeStarterChips() {
        messages.querySelector(".tenant-chat-chips")?.remove();
    }

    function showStarterChips() {
        removeStarterChips();
        const wrap = document.createElement("div");
        wrap.className = "tenant-chat-chips";
        wrap.setAttribute("aria-label", "Câu hỏi gợi ý nhanh");
        for (const text of starterQuestions) {
            const btn = document.createElement("button");
            btn.type = "button";
            btn.className = "tenant-chat-chip";
            btn.textContent = text;
            btn.addEventListener("click", () => {
                input.value = text;
                form.requestSubmit();
            });
            wrap.append(btn);
        }
        messages.append(wrap);
        scrollToLatest();
    }

    async function loadHistory() {
        if (isGuestMode) {
            showStarterChips();
            return;
        }
        try {
            const url = currentSessionId
                ? `/TenantQuestions/History?sessionId=${encodeURIComponent(currentSessionId)}`
                : "/TenantQuestions/History";
            const resp = await fetch(url);
            if (!resp.ok) {
                showStarterChips();
                return;
            }
            const payload = await resp.json();
            const items = payload?.data;
            if (!Array.isArray(items) || items.length === 0) {
                showStarterChips();
                return;
            }

            const lastSession = items[items.length - 1]?.sessionId;
            if (lastSession) {
                currentSessionId = lastSession;
                sessionStorage.setItem("ragSessionId", currentSessionId);
            }

            for (const item of items) {
                addMessage(item.question, true);
                addMessage(item.answer, false);
                const srcs = (item.sources || []).map(s => {
                    const docPrefix = s.documentTitle ? `${s.documentTitle} · ` : "";
                    const pageText = s.pageNumber ? ` (Trang ${s.pageNumber})` : "";
                    return `${docPrefix}${s.title || s.headingPath || ""}${pageText}`;
                }).filter(Boolean);
                addSourcesList(srcs);
            }
            scrollToLatest();
        } catch {
            showStarterChips();
        }
    }

    function addMessage(text, outgoing = false) {
        const item = document.createElement("p");
        item.className = outgoing ? "tenant-chat-bubble tenant-chat-bubble--out" : "tenant-chat-bubble";
        item.textContent = outgoing ? text : text.replace(/\*\*(.+?)\*\*/g, "$1").replace(/\*(.+?)\*/g, "$1");
        messages.append(item);
        scrollToLatest();
    }

    function addSuggestions(suggestions) {
        if (!suggestions || !suggestions.length) return;
        const wrap = document.createElement("div");
        wrap.className = "d-flex flex-wrap gap-1 mt-1 mb-2";
        for (const text of suggestions) {
            const btn = document.createElement("button");
            btn.type = "button";
            btn.className = "btn btn-outline-secondary btn-sm";
            btn.style.fontSize = "0.75rem";
            btn.textContent = text;
            btn.addEventListener("click", () => {
                input.value = text;
                form.requestSubmit();
            });
            wrap.append(btn);
        }
        messages.append(wrap);
        scrollToLatest();
    }

    const resetBtn = document.getElementById("tenantQuestionsReset");
    if (resetBtn) {
        resetBtn.addEventListener("click", () => {
            currentSessionId = (crypto.randomUUID ? crypto.randomUUID().replaceAll("-", "") : String(Date.now()));
            sessionStorage.setItem(sessionKey, currentSessionId);
            messages.innerHTML = "";
            addMessage(isGuestMode
                ? "Xin chào! Mình có thể gợi ý phòng trống theo ngân sách, so sánh giá điện nước & nội quy giữa các khu trọ, hoặc hướng dẫn giữ chỗ 24h cho bạn."
                : "Xin chào! Bạn cần hỏi về nội quy, giá điện nước, tiền cọc, báo hỏng hay thanh toán VietQR?");
            showStarterChips();
            status.textContent = "";
            input.focus();
        });
    }

    input.addEventListener("keydown", event => {
        if (event.key === "Enter" && !event.shiftKey && !event.isComposing) {
            event.preventDefault();
            form.requestSubmit();
        }
    });

    launcher.hidden = false;
    launcher.addEventListener("click", open);
    if (new URLSearchParams(window.location.search).get("openChat") === "1") open();
    toggle.addEventListener("click", () => setCollapsed(!content.hidden));
    document.getElementById("tenantQuestionsClose").addEventListener("click", () => dialog.close());
    dialog.addEventListener("keydown", event => {
        if (event.key === "Escape") dialog.close();
    });
    dialog.addEventListener("close", () => {
        launcher.hidden = false;
        launcher.focus();
    });

    form.addEventListener("submit", async event => {
        event.preventDefault();
        const question = input.value.trim();
        if (!question || send.disabled) return;

        removeStarterChips();

        const data = new FormData(form);
        data.set("dialog", "true");
        if (currentSessionId) data.set("sessionId", currentSessionId);
        addMessage(question, true);
        input.value = "";
        send.disabled = true;
        status.textContent = "Đang tra cứu tài liệu và tạo câu trả lời…";

        try {
            const response = await fetch(form.action, { method: "POST", body: data });
            if (response.redirected) {
                window.location.assign(response.url);
                return;
            }
            if (!response.ok) throw new Error("Question request failed");

            const result = new DOMParser().parseFromString(await response.text(), "text/html");
            const section = result.querySelector("[data-session-id]");
            if (section?.dataset.sessionId) {
                currentSessionId = section.dataset.sessionId;
                sessionStorage.setItem("ragSessionId", currentSessionId);
            }

            const messageId = section?.dataset.messageId ? Number(section.dataset.messageId) : 0;

            const answer = result.querySelector("[data-tenant-answer]");
            const error = result.querySelector("[data-tenant-question-error]");
            if (!answer && !error) throw new Error("Question response missing");

            addMessage((answer ?? error).textContent.trim());
            const sources = Array.from(result.querySelectorAll("[data-tenant-sources] li"))
                .map(el => el.textContent.trim())
                .filter(Boolean);
            addSourcesList(sources);

            const suggestionButtons = Array.from(result.querySelectorAll("[data-suggestion-text]"))
                .map(el => el.getAttribute("data-suggestion-text"))
                .filter(Boolean);
            addSuggestions(suggestionButtons);

            if (error && !input.value) input.value = question;
        } catch {
            addMessage("Chưa thể gửi câu hỏi. Vui lòng thử lại.");
            if (!input.value) input.value = question;
        } finally {
            send.disabled = false;
            status.textContent = "";
            scrollToLatest();
        }
    });
})();
