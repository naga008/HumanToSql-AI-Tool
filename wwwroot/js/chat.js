const { createApp, nextTick } = Vue;

createApp({
    data() {
        return {
            chats: [],
            activeChatId: null,
            messages: [],
            question: "",
            busy: false,
            loadingChats: true,
            inputFocused: false,
            mobileSidebarOpen: false,
            mobileQuestionOpen: false,
            pageError: "",
            status: { databaseConfigured: false, aiConfigured: false, message: "" },
            suggestions: [
                "Show the top 10 customers by total sales",
                "What is the total revenue for each month this year?",
                "Which products have never been ordered?",
                "Compare this month's revenue with last month's revenue"
            ],
            topQuestions: [
                "Show the top 10 customers by total sales",
                "What is the total revenue for each month this year?",
                "Which products have never been ordered?",
                "Show the average order value by city",
                "Which customers have placed more than 5 orders?",
                "Compare this month's revenue with last month's revenue",
                "Show customers from Odisha",
                "Show the top 5 customers from the previous result",
                "Show orders placed in the last 30 days",
                "Show total quantity sold by product"
            ]
        };
    },
    computed: {
        activeChat() {
            return this.chats.find(chat => chat.conversationId === this.activeChatId) || null;
        }
    },
    async mounted() {
        await Promise.all([this.loadStatus(), this.loadChats()]);
        const remembered = localStorage.getItem("humanToSqlActiveChat");
        const preferred = this.chats.find(chat => chat.conversationId === remembered) || this.chats[0];
        if (preferred) await this.openChat(preferred.conversationId);
    },
    methods: {
        async request(url, options = {}) {
            const response = await fetch(url, {
                credentials: "same-origin",
                ...options,
                headers: { "Content-Type": "application/json", ...(options.headers || {}) }
            });
            const text = await response.text();
            let data = {};
            try { data = text ? JSON.parse(text) : {}; }
            catch { data = { error: text || "The server returned an unexpected response." }; }
            if (!response.ok) throw new Error(data.error || `Request failed (${response.status}).`);
            return data;
        },
        async loadStatus() {
            try { this.status = await this.request("/api/chats/status"); }
            catch (error) { this.status.message = error.message; }
        },
        async loadChats() {
            this.loadingChats = true;
            try {
                this.chats = await this.request("/api/chats");
                this.pageError = "";
            } catch (error) {
                this.pageError = error.message;
            } finally {
                this.loadingChats = false;
            }
        },
        async newChat() {
            if (this.busy) return;
            try {
                const chat = await this.request("/api/chats", { method: "POST", body: "{}" });
                this.chats.unshift(chat);
                this.activeChatId = chat.conversationId;
                this.messages = [];
                this.question = "";
                this.pageError = "";
                this.mobileSidebarOpen = false;
                this.mobileQuestionOpen = false;
                localStorage.setItem("humanToSqlActiveChat", this.activeChatId);
                await this.focusComposer();
            } catch (error) {
                this.pageError = error.message;
            }
        },
        async openChat(id) {
            if (this.busy && this.activeChatId !== id) return;
            this.activeChatId = id;
            this.mobileSidebarOpen = false;
            this.mobileQuestionOpen = false;
            localStorage.setItem("humanToSqlActiveChat", id);
            try {
                this.messages = await this.request(`/api/chats/${id}/messages`);
                await this.scrollToBottom();
            } catch (error) {
                this.pageError = error.message;
            }
        },
        async askSuggested(prompt) {
            if (this.busy) return;
            this.mobileQuestionOpen = false;
            this.question = prompt;
            await nextTick();
            await this.sendMessage();
        },
        closeSidePanels() {
            this.mobileSidebarOpen = false;
            this.mobileQuestionOpen = false;
        },
        async sendMessage() {
            const prompt = this.question.trim();
            if (!prompt || this.busy) return;
            this.question = "";
            this.busy = true;
            try {
                if (!this.activeChatId) {
                    const chat = await this.request("/api/chats", { method: "POST", body: "{}" });
                    this.chats.unshift(chat);
                    this.activeChatId = chat.conversationId;
                    localStorage.setItem("humanToSqlActiveChat", this.activeChatId);
                }
                const localId = `pending-${Date.now()}`;
                const userMessage = { localId: `${localId}-user`, role: "user", content: prompt };
                const pendingAssistant = { localId: `${localId}-assistant`, role: "assistant", content: "Waiting for the query generator…", pending: true, streamingSql: "", columns: [], rows: [] };
                this.messages.push(userMessage, pendingAssistant);
                // Read back through the reactive array so SSE callbacks update Vue's proxy, not the raw object.
                const assistantMessage = this.messages[this.messages.length - 1];
                await this.scrollToBottom();

                try {
                    const turn = await this.streamChatTurn(this.activeChatId, prompt, assistantMessage);
                    const lastUserIndex = this.messages.findIndex(message => message.localId === userMessage.localId);
                    const savedUserMessage = turn.userMessage || turn.UserMessage;
                    const savedAssistantMessage = turn.assistantMessage || turn.AssistantMessage;
                    if (!savedUserMessage || !savedAssistantMessage || lastUserIndex < 0) {
                        throw new Error("The server returned an incomplete chat response. Please retry this question.");
                    }
                    this.messages.splice(lastUserIndex, 2, savedUserMessage, savedAssistantMessage);
                    await this.loadChats();
                } catch (error) {
                    assistantMessage.pending = false;
                    assistantMessage.content = error.message;
                }
            } catch (error) {
                this.pageError = error.message;
                this.question = prompt;
            } finally {
                this.busy = false;
                await this.scrollToBottom();
            }
        },
        async streamChatTurn(chatId, prompt, assistantMessage) {
            const response = await fetch(`/api/chats/${chatId}/messages`, {
                method: "POST",
                credentials: "same-origin",
                headers: { "Content-Type": "application/json", "Accept": "text/event-stream" },
                body: JSON.stringify({ question: prompt })
            });
            if (!response.ok) {
                const text = await response.text();
                let payload = {};
                try { payload = text ? JSON.parse(text) : {}; } catch { payload = { error: text }; }
                throw new Error(payload.error || `Request failed (${response.status}).`);
            }
            if (!response.body) throw new Error("Streaming is not available in this browser.");

            const reader = response.body.getReader();
            const decoder = new TextDecoder();
            let buffer = "";
            let completedTurn = null;

            const applyEvent = eventBlock => {
                let eventName = "message";
                const dataLines = [];
                for (const line of eventBlock.split("\n")) {
                    if (line.startsWith("event:")) eventName = line.slice(6).trim();
                    else if (line.startsWith("data:")) dataLines.push(line.slice(5).trimStart());
                }
                if (dataLines.length === 0) return;
                const payload = JSON.parse(dataLines.join("\n"));
                if (eventName === "status") {
                    assistantMessage.phase = payload.phase;
                    assistantMessage.content = payload.message || "Working…";
                } else if (eventName === "delta") {
                    if (payload.kind === "sql") {
                        assistantMessage.streamingSql += payload.text || "";
                        if (assistantMessage.phase !== "executing") assistantMessage.content = "Generating SQL…";
                    } else if (payload.kind === "clarification") {
                        assistantMessage.streamedClarification = (assistantMessage.streamedClarification || "") + (payload.text || "");
                        assistantMessage.content = assistantMessage.streamedClarification;
                    }
                } else if (eventName === "complete") {
                    completedTurn = payload;
                } else if (eventName === "error") {
                    throw new Error(payload.message || "The streamed response failed.");
                }
            };

            const processBuffer = final => {
                let boundary;
                while ((boundary = buffer.indexOf("\n\n")) >= 0) {
                    applyEvent(buffer.slice(0, boundary).replaceAll("\r", ""));
                    buffer = buffer.slice(boundary + 2);
                }
                if (final && buffer.trim()) {
                    applyEvent(buffer.replaceAll("\r", ""));
                    buffer = "";
                }
            };

            while (true) {
                const { value, done } = await reader.read();
                buffer += decoder.decode(value || new Uint8Array(), { stream: !done });
                processBuffer(done);
                if (done) break;
            }
            if (!completedTurn) throw new Error("The response stream ended before the query finished.");
            return completedTurn;
        },
        async focusComposer() {
            await nextTick();
            document.querySelector(".composer textarea")?.focus();
        },
        async scrollToBottom() {
            await nextTick();
            const list = this.$refs.messageList;
            if (list) list.scrollTop = list.scrollHeight;
        }
    }
}).mount("#chat-app");
