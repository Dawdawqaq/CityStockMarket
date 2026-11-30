declare module "cs2/api" {
    interface ValueBinding<T> {
        readonly value: T;
    }

    export function bindValue<T>(group: string, name: string, fallback: T): ValueBinding<T>;
    export function useValue<T>(binding: ValueBinding<T>): T;
    export function trigger(group: string, name: string, ...args: unknown[]): void;
}

declare module "cs2/modding" {
    import { ComponentType } from "react";
    export type ModRegistrar = (registry: {
        append(target: "GameTopLeft", component: ComponentType): void;
        registry: ReadonlyMap<string, { classes?: Record<string, string> }>;
    }) => void;
}

declare module "cs2/l10n" {
    export enum Unit { Weight, IntegerRounded }
    export const LocalizedNumber: import("react").ComponentType<{ value: number; unit: Unit }>;
    export function useLocalization(): { translate(key: string, fallback?: string): string };
}

declare module "cs2/input" {
    import type { ComponentType, PropsWithChildren } from "react";
    type MarketInputAction = "Back" | "Pause Menu";
    export const InputActionConsumer: ComponentType<PropsWithChildren<{
        actions: Record<MarketInputAction, () => void>;
        ignoreFocusState?: boolean;
    }>>;
}

declare module "cs2/ui" {
    import type { ComponentType, ReactElement, ReactNode } from "react";
    export const FloatingButton: ComponentType<{
        src: string;
        selected: boolean;
        "aria-label": string;
        "aria-expanded": boolean;
        onSelect: () => void;
    }>;
    export const Tooltip: ComponentType<{ tooltip: ReactNode; children: ReactElement }>;
}

declare module "react-dom" {
    import type { ReactNode, ReactPortal } from "react";
    export function createPortal(children: ReactNode, container: Element): ReactPortal;
}

declare module "*.css";
declare module "*.png" {
    const url: string;
    export default url;
}
