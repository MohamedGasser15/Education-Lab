/**
 * Coordinates periodic session refresh via server-side HttpOnly cookies.
 * Never reads AuthToken or RefreshToken from document.cookie.
 */
class TokenManager {
    constructor() {
        this.isRefreshing = false;
        this.refreshInterval = 120000; // 2 minutes
        this.timerId = null;
        this.init();
    }

    init() {
        if (document.body?.dataset?.authenticated !== 'true') {
            return;
        }
        this.timerId = setInterval(() => this.refreshToken(), this.refreshInterval);
    }

    async refreshToken() {
        if (this.isRefreshing) {
            return;
        }

        const verificationToken = document.querySelector('input[name="__RequestVerificationToken"]')?.value;
        if (!verificationToken) {
            return;
        }

        this.isRefreshing = true;
        try {
            const response = await fetch('/Learner/Auth/RefreshToken', {
                method: 'POST',
                credentials: 'same-origin',
                headers: {
                    'Content-Type': 'application/json',
                    'RequestVerificationToken': verificationToken,
                    'X-Requested-With': 'XMLHttpRequest'
                },
                body: JSON.stringify({})
            });

            if (response.status === 401) {
                this.handleLogout();
            }
        } catch (error) {
            console.error('Token refresh failed:', error);
        } finally {
            this.isRefreshing = false;
        }
    }

    handleLogout() {
        if (this.timerId) {
            clearInterval(this.timerId);
            this.timerId = null;
        }
        window.location.href = '/Learner/Auth/Login';
    }

    async manualRefresh() {
        await this.refreshToken();
    }
}

document.addEventListener('DOMContentLoaded', function () {
    if (document.body?.dataset?.authenticated === 'true') {
        window.tokenManager = new TokenManager();
    }
});

if (typeof module !== 'undefined' && module.exports) {
    module.exports = TokenManager;
}
