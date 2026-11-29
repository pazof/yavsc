let loginPopup;

export function getCallbackUri() {
    return `${window.location.origin}/callback.html`;
}

export function openLoginPopup() {
    if (loginPopup && !loginPopup.closed) {
        loginPopup.close();
    }

    loginPopup = window.open("about:blank", "postit-oidc-login", "popup,width=520,height=720");
    if (!loginPopup) {
        return false;
    }

    loginPopup.document.title = "Connexion à PostIt";
    loginPopup.document.body.textContent = "Ouverture de la page de connexion…";
    return true;
}

export function closeLoginPopup() {
    if (loginPopup && !loginPopup.closed) {
        loginPopup.close();
    }
    loginPopup = undefined;
}

export function navigateAndWait(startUrl, callbackPath, timeoutMilliseconds) {
    const popup = loginPopup;
    if (!popup || popup.closed) {
        return Promise.resolve(JSON.stringify({ kind: "cancel" }));
    }

    const expectedCallback = new URL(callbackPath, window.location.href);

    return new Promise((resolve, reject) => {
        let settled = false;
        const finish = (result) => {
            if (settled) return;
            settled = true;
            clearInterval(closeCheck);
            clearTimeout(timeout);
            window.removeEventListener("message", onMessage);
            resolve(JSON.stringify(result));
        };

        const onMessage = (event) => {
            if (event.source !== popup || event.origin !== expectedCallback.origin) return;
            if (event.data?.type !== "postit-oidc-callback" || typeof event.data.url !== "string") return;

            let callback;
            try {
                callback = new URL(event.data.url);
            } catch {
                return;
            }

            if (callback.origin !== expectedCallback.origin || callback.pathname !== expectedCallback.pathname) return;
            finish({ kind: "success", response: callback.href });
        };

        const closeCheck = setInterval(() => {
            if (popup.closed) finish({ kind: "cancel" });
        }, 200);
        const timeout = setTimeout(() => finish({ kind: "timeout" }), timeoutMilliseconds);
        window.addEventListener("message", onMessage);

        try {
            popup.location.replace(startUrl);
        } catch (error) {
            clearInterval(closeCheck);
            clearTimeout(timeout);
            window.removeEventListener("message", onMessage);
            settled = true;
            reject(error);
        }
    });
}

export function getSessionValue(key) {
    return window.sessionStorage.getItem(key);
}

export function setSessionValue(key, value) {
    window.sessionStorage.setItem(key, value);
}

export function removeSessionValue(key) {
    window.sessionStorage.removeItem(key);
}
