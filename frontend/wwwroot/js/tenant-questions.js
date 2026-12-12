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
    let currentSessionId = sessionStorage.getItem("ragSessionId") || "";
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

    function addFeedbackBar(messageId, initialRating = 0) {
        if (!messageId) return;
        const bar = document.createElement("div");
        bar.className = "tenant-chat-feedback";

        const btnUp = document.createElement("button");
        btnUp.type = "button";
        btnUp.className = "tenant-chat-fb-btn" + (initialRating === 1 ? " is-active-up" : "");
        btnUp.textContent = "👍 Hữu ích";

        const btnDown = document.createElement("button");
        btnDown.type = "button";
        btnDown.className = "tenant-chat-fb-btn" + (initialRating === -1 ? " is-active-down" : "");
        btnDown.textContent = "👎 Chưa đúng";

        const note = document.createElement("span");
        if (initialRating === 1) note.textContent = "Đã đánh giá hữu ích";
        else if (initialRating === -1) note.textContent = "Đã gửi chủ trọ xem lại";

        async function sendRating(rating) {
            const tokenInput = form.querySelector('input[name="__RequestVerificationToken"]');
            const fd = new FormData();
            if (tokenInput) fd.append("__RequestVerificationToken", tokenInput.value);
            fd.append("messageId", String(messageId));
            fd.append("rating", String(rating));

            btnUp.disabled = true;
            btnDown.disabled = true;
            try {
                const resp = await fetch("/TenantQuestions/Feedback", { method: "POST", body: fd });
                if (resp.ok) {
                    btnUp.classList.toggle("is-active-up", rating === 1);
                    btnDown.classList.toggle("is-active-down", rating === -1);
                    note.textContent = rating === 1 ? "Cảm ơn phản hồi!" : "Đã báo chủ trọ cập nhật nội quy";
                } else {
                    note.textContent = "Chưa gửi được đánh giá";
                }
            } catch {
                note.textContent = "Lỗi kết nối";
            } finally {
                btnUp.disabled = false;
                btnDown.disabled = false;
            }
        }

        btnUp.addEventListener("click", () => sendRating(1));
        btnDown.addEventListener("click", () => sendRating(-1));
        bar.append(btnUp, btnDown, note);
        messages.append(bar);
    }

    async function loadHistory() {
        try {
            const url = currentSessionId
                ? `/TenantQuestions/History?sessionId=${encodeURIComponent(currentSessionId)}`
                : "/TenantQuestions/History";
            const resp = await fetch(url);
            if (!resp.ok) return;
            const payload = await resp.json();
            const items = payload?.data;
            if (!Array.isArray(items) || items.length === 0) return;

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
                addFeedbackBar(item.id, item.feedback || 0);
            }
            scrollToLatest();
        } catch {
            // Bỏ qua nếu chưa có lịch sử
        }
    }

    function addMessage(text, outgoing = false) {
        const item = document.createElement("p");
        item.className = outgoing ? "tenant-chat-bubble tenant-chat-bubble--out" : "tenant-chat-bubble";
        item.textContent = text;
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

    launcher.hidden = false;
    launcher.addEventListener("click", open);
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
            if (answer && messageId > 0) addFeedbackBar(messageId, 0);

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
