import { expect, test } from "bun:test"
import { isCollidingDevShortcut, resolveIdentity } from "./identity"

test.each([
  {
    channel: "dev",
    packaged: true,
    appName: "Super Tia Dev",
    appID: "ai.supertia.desktop.dev",
    appUserModelID: "ai.supertia.desktop.dev",
  },
  {
    channel: "beta",
    packaged: true,
    appName: "Super Tia Beta",
    appID: "ai.supertia.desktop.beta",
    appUserModelID: "ai.supertia.desktop.beta",
  },
  {
    channel: "prod",
    packaged: true,
    appName: "Super Tia",
    appID: "ai.supertia.desktop",
    appUserModelID: "ai.supertia.desktop",
  },
  {
    channel: "local",
    packaged: false,
    appName: "Super Tia Dev",
    appID: "ai.supertia.desktop.dev",
    appUserModelID: "ai.supertia.desktop.local",
  },
  {
    channel: "dev",
    packaged: false,
    appName: "Super Tia Dev",
    appID: "ai.supertia.desktop.dev",
    appUserModelID: "ai.supertia.desktop.local",
  },
] as const)(
  "identity for $channel (packaged=$packaged) isolates unpackaged AUMID from installed channels",
  ({ channel, packaged, appName, appID, appUserModelID }) => {
    expect(resolveIdentity(channel, packaged)).toEqual({ appName, appID, appUserModelID })
  },
)

const installedExe = "C:\\Users\\user\\AppData\\Local\\Programs\\ai.supertia.desktop.dev\\Super Tia Dev.exe"

const devElectron = "D:\\repo\\node_modules\\electron\\dist\\electron.exe"

test.each([
  {
    name: "unpackaged Electron.lnk claiming the installed dev AUMID",
    shortcut: { appUserModelId: "ai.supertia.desktop.dev", target: devElectron },
    expected: true,
  },
  {
    name: "case-insensitive AUMID match",
    shortcut: { appUserModelId: "AI.Supertia.Desktop.Dev", target: devElectron },
    expected: true,
  },
  {
    name: "unpackaged Electron.lnk with the isolated local AUMID",
    shortcut: { appUserModelId: "ai.supertia.desktop.local", target: devElectron },
    expected: false,
  },
  {
    name: "unrelated app shortcut",
    shortcut: { appUserModelId: "com.example.other", target: devElectron },
    expected: false,
  },
  {
    name: "shortcut without an AUMID",
    shortcut: { target: devElectron },
    expected: false,
  },
  {
    name: "shortcut targeting the installed executable itself",
    shortcut: { appUserModelId: "ai.supertia.desktop.dev", target: installedExe.toLowerCase() },
    expected: false,
  },
])("isCollidingDevShortcut returns $expected for $name", ({ shortcut, expected }) => {
  expect(isCollidingDevShortcut(shortcut, "ai.supertia.desktop.dev", installedExe)).toBe(expected)
})
