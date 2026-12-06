// Super Tia's mark: an S drawn as a trace of three bars, with a node at each end. It takes the text
// color, so it reads on every surface that shows it.
export function SuperTiaLogo(props: { class?: string }) {
  return (
    <svg
      data-component="supertia-logo"
      aria-hidden="true"
      class={props.class}
      viewBox="0 0 16 20"
      fill="none"
      xmlns="http://www.w3.org/2000/svg"
    >
      <path opacity="0.35" d="M2 0H6V4H2ZM10 16H14V20H10Z" fill="currentColor" />
      <path d="M2 0H14V4H6V8H14V20H2V16H10V12H2V0Z" fill="currentColor" />
    </svg>
  )
}

/** The name the first releases of OpenCode's app used for its logo; the same Super Tia mark. */
export const OpenCodeLogo = SuperTiaLogo
