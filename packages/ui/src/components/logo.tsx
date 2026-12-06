import { type ComponentProps } from "solid-js"

// Super Tia's mark is an S drawn as a trace: three bars joined by two sides, with a node at each end.
// The nodes take the weak icon color and the trace the strong one, so the mark follows the theme.

/** The trace of the mark on a 16 by 20 grid. */
const trace = "M2 0H14V4H6V8H14V20H2V16H10V12H2V0Z"

const traceLarge = "M10 0H70V20H30V40H70V100H10V80H50V60H10V0Z"

export const Mark = (props: { class?: string }) => {
  return (
    <svg
      data-component="logo-mark"
      classList={{ [props.class ?? ""]: !!props.class }}
      viewBox="0 0 16 20"
      fill="none"
      xmlns="http://www.w3.org/2000/svg"
    >
      <path data-slot="logo-mark-nodes" d="M2 0H6V4H2ZM10 16H14V20H10Z" fill="var(--icon-weak-base)" />
      <path data-slot="logo-mark-trace" d={trace} fill="var(--icon-strong-base)" />
    </svg>
  )
}

export const Splash = (props: Pick<ComponentProps<"svg">, "ref" | "class">) => {
  return (
    <svg
      ref={props.ref}
      data-component="logo-splash"
      classList={{ [props.class ?? ""]: !!props.class }}
      viewBox="0 0 80 100"
      fill="none"
      xmlns="http://www.w3.org/2000/svg"
    >
      <path d="M10 0H30V20H10ZM50 80H70V100H50Z" fill="var(--icon-base)" />
      <path d={traceLarge} fill="var(--icon-strong-base)" />
    </svg>
  )
}

export const Logo = (props: { class?: string }) => {
  return (
    <svg
      xmlns="http://www.w3.org/2000/svg"
      viewBox="0 0 234 42"
      fill="none"
      classList={{ [props.class ?? ""]: !!props.class }}
    >
      <g data-slot="logo-wordmark">
        <path d="M2 6H14V10H6V14H14V26H2V22H10V18H2V6Z" fill="var(--icon-weak-base)" />
        <text
          x="24"
          y="31"
          font-family="var(--font-family-sans)"
          font-size="30"
          font-weight="600"
          letter-spacing="-0.8"
          fill="var(--icon-strong-base)"
        >
          Super Tia
        </text>
      </g>
    </svg>
  )
}
