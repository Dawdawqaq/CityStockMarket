import { useMemo } from "react";
import { bindValue, useValue } from "cs2/api";

export function bindJsonValue<T>(group: string, name: string, fallback: T) {
    return { binding: bindValue(group, `${name}Json`, ""), fallback };
}

export function useJsonValue<T>({ binding, fallback }: ReturnType<typeof bindJsonValue<T>>): T {
    const json = useValue(binding);
    return useMemo(() => {
        if (!json) return fallback;
        try {
            return JSON.parse(json) ?? fallback;
        } catch {
            return fallback;
        }
    }, [json, fallback]);
}
