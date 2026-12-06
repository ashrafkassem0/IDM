interface ChromeStorageChange {
    newValue?: unknown;
}

interface ChromeContextMenuInfo {
    menuItemId: string | number;
    linkUrl?: string;
    selectionText?: string;
    pageUrl?: string;
}

declare namespace chrome {
    namespace runtime {
        const lastError: { message?: string } | undefined;

        function sendNativeMessage(
            hostName: string,
            message: Record<string, string>,
            responseCallback?: (response: unknown) => void,
        ): void;

        function sendMessage(
            message: Record<string, string>,
            responseCallback?: (response: unknown) => void,
        ): void;

        const onMessage: {
            addListener(
                callback: (
                    message: unknown,
                    sender: unknown,
                    sendResponse: (response: unknown) => void,
                ) => boolean | void,
            ): void;
        };

        const onInstalled: {
            addListener(callback: () => void): void;
        };
    }

    namespace contextMenus {
        function removeAll(callback?: () => void): void;

        function create(createProperties: {
            id: string;
            title: string;
            contexts: string[];
        }): void;

        const onClicked: {
            addListener(callback: (info: ChromeContextMenuInfo) => void): void;
        };
    }

    namespace storage {
        const local: {
            get(key: string): Promise<Record<string, unknown>>;
            set(items: Record<string, unknown>): Promise<void>;
        };

        const onChanged: {
            addListener(
                callback: (changes: Record<string, ChromeStorageChange>, areaName: string) => void,
            ): void;
        };
    }
}
