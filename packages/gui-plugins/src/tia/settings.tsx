import { createSignal, For, Show } from "solid-js"
import { createLatest, type ServerRef, usePlugin } from "@opencode/plugin/gui"
import type { Preset, Secret, Settings } from "@opencode/schema/supertia"
import { message } from "./api"
import { Tia } from "./contract"
import type definition from "./index"
import { useServer } from "./state"

/** A part of the page: what a change of it ended with is said under its rows. */
type Part = "status" | "defaults" | "rules" | "presets" | "glm" | "import"

/**
 * The TIA Portal settings: the worker and the trust, the defaults, the rules, the MCP and GLM presets, and the
 * import from TIA Agent. Everything goes through Super Tia's RPC on the server; the two worker commands (approve
 * and doctor) run a program on this computer, so they need the main process of the desktop app.
 */
export default function SettingsPage(props: { server: () => ServerRef | undefined }) {
  const ctx = usePlugin<typeof definition>()
  const main = ctx.desktop ? ctx.main(Tia) : undefined
  const [said, setSaid] = createSignal<{ part: Part; text: string; failed?: boolean } | undefined>()
  const [busy, setBusy] = createSignal(false)
  const { call, key, refresh } = useServer(props.server)

  // Everything is read again after a change.
  const status = createLatest(key, (_key, signal) => call(signal).status())
  const presets = createLatest(key, (_key, signal) => call(signal).presets())
  const rulesFile = createLatest(key, (_key, signal) => call(signal).rules())

  const settings = () => status.latest?.settings
  const worker = () => status.latest?.worker
  const server = () => status.latest?.server
  const secrets = () => presets.latest?.secrets ?? []
  const idle = () => busy() || !settings()
  /** True where the main process runs the plugin's commands: the desktop app, not the web. */
  const runnable = () => !!main && !!props.server()

  /** What a command printed, in its own dialog. */
  const report = (text: string) =>
    ctx.dialogs.open((handle) => (
      <ctx.ui.Dialog
        title={ctx.t("report.title")}
        size="large"
        footer={
          <ctx.ui.Button variant="neutral" onClick={() => handle.close()}>
            {ctx.t("common.close")}
          </ctx.ui.Button>
        }
      >
        <pre class="tia-log" style={{ "max-height": "none", "user-select": "text" }}>
          {text}
        </pre>
      </ctx.ui.Dialog>
    ))

  /** Runs one change of a part, reads everything again, and says what became of it under that part. */
  const change = async (part: Part, run: () => Promise<string | undefined>) => {
    setBusy(true)
    setSaid(undefined)

    try {
      const text = await run()
      refresh()

      if (text) setSaid({ part, text })
    } catch (cause) {
      setSaid({ part, text: message(cause), failed: true })
    } finally {
      setBusy(false)
    }
  }

  /** Runs one worker command and shows what it printed; it says so where the main process is missing. */
  const command = (part: Part, run: (client: NonNullable<typeof main>) => Promise<{ text: string }>) =>
    change(part, async () => {
      if (!main) return ctx.t("common.unavailable")

      report((await run(main)).text)

      return undefined
    })

  const save = (patch: Partial<Settings>) =>
    change("defaults", async () => {
      await call().settings({ ...settings()!, ...patch })

      return undefined
    })

  /** Asks for the one secret a preset needs, adds it, and shows what the server said. */
  const add = async (part: Part, id: string, name: string, secret?: Secret) => {
    let token: string | undefined

    if (secret) {
      token = await ctx.dialogs.prompt({
        title: ctx.t("presets.token.title", { name }),
        description: secret.help,
        placeholder: secret.name,
        secret: true,
        submit: ctx.t("presets.add"),
      })

      if (token === undefined) return
    }

    await change(part, async () => {
      report((await call().presetAdd(id, token)).text)

      return undefined
    })
  }

  const [folder, setFolder] = createSignal("")
  const [rules, setRules] = createSignal<string | undefined>()

  /** The help of a row with a worker command, with why its buttons are off where the main process is missing. */
  const commandHelp = (help: string) => (
    <>
      {help}
      <Show when={!main}>
        <br />
        {ctx.t("common.unavailable.help")}
      </Show>
    </>
  )

  /** What went wrong in the reads, and what a change of the part ended with; nothing while all went well. */
  const Outcome = (props: { part: Part }) => (
    <>
      <Show when={props.part === "status" && (status.error ?? presets.error ?? rulesFile.error)}>
        {(cause) => (
          <p class="tia-error tia-small" role="alert">
            {message(cause())}
          </p>
        )}
      </Show>
      <Show when={said()?.part === props.part && said()}>
        {(current) => (
          <p classList={{ "tia-small": true, "tia-error": current().failed }} role={current().failed ? "alert" : "status"}>
            {current().text}
          </p>
        )}
      </Show>
    </>
  )

  return (
    <ctx.ui.SettingsLayout
      title={ctx.t("settings.title")}
      description={ctx.t("settings.description")}
      actions={
        <Show when={busy()}>
          <ctx.ui.Loader size="small" />
        </Show>
      }
    >
      <Show when={!props.server()}>
        <p class="tia-error tia-small" role="alert">
          {ctx.t("common.serverMissing")}
        </p>
      </Show>

      <ctx.ui.SettingsSection title={ctx.t("settings.status.title")} footer={<Outcome part="status" />}>
        <ctx.ui.SettingsRow
          title={ctx.t("settings.status.worker")}
          description={worker()?.found === false ? ctx.t("settings.status.missing.help") : worker()?.server}
          id="tia"
        >
          <span class="tia-badge" data-tone={worker() ? (worker()?.found ? "success" : "danger") : undefined}>
            {status.latest ? (worker()?.found ? ctx.t("settings.status.found") : ctx.t("settings.status.missing")) : ctx.t("common.loading")}
          </span>
        </ctx.ui.SettingsRow>
        <ctx.ui.SettingsRow title={ctx.t("settings.status.server")} description={server()?.error} id="tia-server">
          <span classList={{ "tia-small": true, "tia-success": server()?.status === "connected", "tia-error": !!server() && server()?.status !== "connected" }}>
            {status.latest ? (server()?.status ?? "—") : ctx.t("common.loading")}
          </span>
        </ctx.ui.SettingsRow>
        <ctx.ui.SettingsRow title={ctx.t("settings.start.picker")} description={ctx.t("settings.start.picker.help")} id="tia-start">
          <ctx.ui.Switch
            label={ctx.t("settings.start.picker")}
            checked={ctx.stores.start.value?.picker ?? true}
            onChange={(on) => ctx.stores.start.update((draft) => {
              draft.picker = on
            })}
          />
        </ctx.ui.SettingsRow>
        <ctx.ui.SettingsRow title={ctx.t("settings.status.approve")} description={commandHelp(ctx.t("settings.status.approve.help"))} id="tia-approve">
          <div class="tia-stack" style={{ gap: "6px", "align-items": "flex-end" }}>
            <ctx.ui.Button size="small" variant="neutral" disabled={busy() || !runnable()} onClick={() => void command("status", (client) => client.approve({ dryRun: true }))}>
              {ctx.t("settings.status.approve.dry")}
            </ctx.ui.Button>
            <ctx.ui.Button size="small" variant="contrast" disabled={busy() || !runnable()} busy={busy()} onClick={() => void command("status", (client) => client.approve({ dryRun: false }))}>
              {ctx.t("settings.status.approve")}
            </ctx.ui.Button>
          </div>
        </ctx.ui.SettingsRow>
        <ctx.ui.SettingsRow title={ctx.t("settings.status.doctor")} description={commandHelp(ctx.t("settings.status.doctor.help"))} id="tia-doctor">
          <ctx.ui.Button size="small" variant="neutral" disabled={busy() || !runnable()} onClick={() => void command("status", (client) => client.doctor())}>
            {ctx.t("settings.status.doctor")}
          </ctx.ui.Button>
        </ctx.ui.SettingsRow>
      </ctx.ui.SettingsSection>

      <ctx.ui.SettingsSection title={ctx.t("defaults.title")} footer={<Outcome part="defaults" />}>
        <ctx.ui.SettingsRow title={ctx.t("defaults.version")} description={ctx.t("defaults.version.help")} id="tia-defaults">
          <ctx.ui.Select<string>
            label={ctx.t("defaults.version")}
            value={settings()?.defaultVersion === undefined ? "auto" : String(settings()?.defaultVersion)}
            onChange={(value) => void save({ defaultVersion: value === "auto" ? undefined : Number(value) })}
            disabled={idle()}
            options={[
              { value: "auto", label: ctx.t("defaults.version.auto") },
              { value: "16", label: "TIA Portal V16" },
              { value: "18", label: "TIA Portal V18" },
              { value: "21", label: "TIA Portal V21" },
            ]}
          />
        </ctx.ui.SettingsRow>
        <ctx.ui.SettingsRow title={ctx.t("defaults.languages")} description={ctx.t("defaults.languages.help")}>
          <div class="tia-row">
            <For each={["scl", "stl"] as const}>
              {(language) => (
                <ctx.ui.Switch
                  label={language.toUpperCase()}
                  checked={settings()?.languages.includes(language) ?? false}
                  disabled={idle()}
                  onChange={(on) =>
                    void save({
                      languages: on ? [...settings()!.languages.filter((item) => item !== language), language] : settings()!.languages.filter((item) => item !== language),
                    })
                  }
                />
              )}
            </For>
          </div>
        </ctx.ui.SettingsRow>
      </ctx.ui.SettingsSection>

      <ctx.ui.SettingsSection footer={<Outcome part="rules" />}>
        <ctx.ui.SettingsRow
          title={ctx.t("rules.title")}
          description={rulesFile.latest ? ctx.t("rules.file", { file: rulesFile.latest.file }) : ctx.t("rules.description")}
          id="tia-rules"
        >
          <div class="tia-stack" style={{ width: "clamp(240px, 38vw, 420px)" }}>
            <textarea
              class="tia-input"
              rows="8"
              aria-label={ctx.t("rules.title")}
              placeholder={ctx.t("rules.placeholder")}
              value={rules() ?? rulesFile.latest?.text ?? ""}
              onInput={(event) => setRules(event.currentTarget.value)}
              disabled={busy() || !rulesFile.latest}
            />
            <div>
              <ctx.ui.Button
                size="small"
                variant="contrast"
                disabled={busy() || rules() === undefined || !rulesFile.latest}
                onClick={() =>
                  void change("rules", async () => {
                    await call().rules(rules())

                    return ctx.t("rules.saved")
                  })
                }
              >
                {ctx.t("rules.save")}
              </ctx.ui.Button>
            </div>
          </div>
        </ctx.ui.SettingsRow>
      </ctx.ui.SettingsSection>

      <ctx.ui.SettingsSection footer={<Outcome part="presets" />}>
        <ctx.ui.SettingsRow title={ctx.t("presets.title")} description={ctx.t("presets.description")} />
        <For each={presets.latest?.mcp ?? []}>
          {(preset: Preset) => (
            <ctx.ui.SettingsRow title={preset.name} description={`${preset.description} ${ctx.t(preset.secret ? "presets.needs" : "presets.needsNothing", { secret: secrets().find((item) => item.id === preset.secret)?.name ?? preset.secret ?? "" })}`}>
              <Show when={!preset.added} fallback={<span class="tia-badge" data-tone="success">{ctx.t("presets.added")}</span>}>
                <ctx.ui.Button size="small" variant="neutral" disabled={busy()} onClick={() => void add("presets", preset.id, preset.name, secrets().find((item) => item.id === preset.secret))}>
                  {ctx.t("presets.add")}
                </ctx.ui.Button>
              </Show>
            </ctx.ui.SettingsRow>
          )}
        </For>
      </ctx.ui.SettingsSection>

      <ctx.ui.SettingsSection footer={<Outcome part="glm" />}>
        <ctx.ui.SettingsRow title={ctx.t("glm.title")} description={ctx.t("glm.description")} />
        <ctx.ui.SettingsRow title={ctx.t("glm.mainSettings.title")} description={ctx.t("glm.mainSettings.help")} />
        <ctx.ui.SettingsRow title={ctx.t("glm.catalogue")}>
          <div class="tia-row" style={{ gap: "6px" }}>
            <Show when={presets.latest?.glm?.catalogue}>
              <span class="tia-badge" data-tone="success">{ctx.t("presets.added")}</span>
            </Show>
            <ctx.ui.Button size="small" variant="neutral" disabled={busy()} onClick={() => void add("glm", "glm", "z.ai GLM", secrets().find((item) => item.id === "zai-key"))}>
              {ctx.t(presets.latest?.glm?.catalogue ? "presets.update" : "presets.add")}
            </ctx.ui.Button>
          </div>
        </ctx.ui.SettingsRow>
        <ctx.ui.SettingsRow title={ctx.t("glm.anthropic")}>
          <div class="tia-row" style={{ gap: "6px" }}>
            <Show when={presets.latest?.glm?.anthropic}>
              <span class="tia-badge" data-tone="success">{ctx.t("presets.added")}</span>
            </Show>
            <ctx.ui.Button size="small" variant="neutral" disabled={busy()} onClick={() => void add("glm", "glm-anthropic", "z.ai GLM", secrets().find((item) => item.id === "zai-key"))}>
              {ctx.t(presets.latest?.glm?.anthropic ? "presets.update" : "presets.add")}
            </ctx.ui.Button>
          </div>
        </ctx.ui.SettingsRow>
      </ctx.ui.SettingsSection>

      <ctx.ui.SettingsSection footer={<Outcome part="import" />}>
        <ctx.ui.SettingsRow title={ctx.t("import.title")} description={ctx.t("import.description")}>
          <div class="tia-stack" style={{ width: "clamp(240px, 38vw, 420px)" }}>
            <ctx.ui.TextInput label={ctx.t("import.folder")} placeholder={ctx.t("import.folder")} value={folder()} onInput={setFolder} disabled={busy()} />
            <div class="tia-row">
              <ctx.ui.Button
                size="small"
                variant="neutral"
                disabled={busy()}
                onClick={() =>
                  void change("import", async () => {
                    report((await call().importPreview(folder().trim() || undefined)).text)

                    return undefined
                  })
                }
              >
                {ctx.t("import.preview")}
              </ctx.ui.Button>
              <ctx.ui.Button
                size="small"
                variant="contrast"
                disabled={busy()}
                onClick={() =>
                  void change("import", async () => {
                    if (!(await ctx.dialogs.confirm({ title: ctx.t("import.title"), description: ctx.t("import.apply.help") }))) return undefined

                    report((await call().importApply(folder().trim() ? { folder: folder().trim() } : {})).text)

                    return undefined
                  })
                }
              >
                {ctx.t("import.apply")}
              </ctx.ui.Button>
            </div>
          </div>
        </ctx.ui.SettingsRow>
      </ctx.ui.SettingsSection>
    </ctx.ui.SettingsLayout>
  )
}
