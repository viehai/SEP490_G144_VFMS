(() => {
    const setupPath = new URL("auth/setup-password", document.baseURI).pathname;
    const resetPath = new URL("auth/reset-password", document.baseURI).pathname;

    function currentPath() {
        return new URL(window.location.href).pathname.replace(/\/$/, "").toLowerCase();
    }

    function fragmentReader(path) {
        function capture() {
            const url = new URL(window.location.href);
            if (currentPath() !== path.toLowerCase()) return null;

            if (url.hash || url.search) {
                window.history.replaceState(window.history.state, "", path);
            }
            return url.hash || null;
        }

        let initialFragment = capture();
        return {
            takeFragment() {
                const fragment = capture() ?? initialFragment;
                initialFragment = null;
                return fragment;
            }
        };
    }

    window.vfmsCustomerSetup = fragmentReader(setupPath);
    window.vfmsPasswordReset = fragmentReader(resetPath);

    window.addEventListener("hashchange", () => {
        // Pasting a fresh email link into the same page can be a same-document navigation.
        if ([setupPath, resetPath].some(path => path.toLowerCase() === currentPath())
            && new URL(window.location.href).hash) {
            window.location.reload();
        }
    });
})();
