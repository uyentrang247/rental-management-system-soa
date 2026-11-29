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
    }

    function addMessage(text, outgoing = false) {
        const item = document.createElement("p");
        item.className = outgoing ? "tenant-chat-bubble tenant-chat-bubble--out" : "tenant-chat-bubble";
        item.textContent = text;
        messages.append(item);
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
        addMessage(question, true);
        input.value = "";
        send.disabled = true;
        status.textContent = "Đang tìm câu trả lời…";

        try {
            const response = await fetch(form.action, { method: "POST", body: data });
            if (response.redirected) {
                window.location.assign(response.url);
                return;
            }
            if (!response.ok) throw new Error("Question request failed");

            const result = new DOMParser().parseFromString(await response.text(), "text/html");
            const answer = result.querySelector("[data-tenant-answer]");
            const error = result.querySelector("[data-tenant-question-error]");
            if (!answer && !error) throw new Error("Question response missing");

            addMessage((answer ?? error).textContent.trim());
            const sources = result.querySelectorAll("[data-tenant-sources] li");
            if (sources.length) {
                const list = document.createElement("ul");
                list.className = "tenant-chat-sources";
                list.setAttribute("aria-label", "Nguồn");
                for (const source of sources) {
                    const item = document.createElement("li");
                    item.textContent = source.textContent.trim();
                    list.append(item);
                }
                messages.append(list);
            }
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