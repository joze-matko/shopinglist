#!/usr/bin/env node
// Creates local, git-ignored development configuration with freshly generated secrets:
//   src/backend/ShoppingList.Api/local.settings.json  (signing key, VAPID key pair)
//   src/frontend/.env.local                          (dev sign-in flag, VAPID public key)
// Existing files are never overwritten unless --force is given.
import { generateKeyPairSync, randomBytes } from 'node:crypto'
import { existsSync, readFileSync, writeFileSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'

const root = join(dirname(fileURLToPath(import.meta.url)), '..')
const force = process.argv.includes('--force')
const b64url = (buf) => Buffer.from(buf).toString('base64').replace(/=+$/, '').replace(/\+/g, '-').replace(/\//g, '_')

// VAPID: P-256 key pair; public key as uncompressed point, private key as raw scalar (base64url).
const { publicKey, privateKey } = generateKeyPairSync('ec', { namedCurve: 'prime256v1' })
const pubJwk = publicKey.export({ format: 'jwk' })
const privJwk = privateKey.export({ format: 'jwk' })
const vapidPublic = b64url(Buffer.concat([Buffer.from([4]), Buffer.from(pubJwk.x, 'base64url'), Buffer.from(pubJwk.y, 'base64url')]))
const vapidPrivate = privJwk.d

const apiSettings = join(root, 'src/backend/ShoppingList.Api/local.settings.json')
if (!existsSync(apiSettings) || force) {
  const settings = JSON.parse(readFileSync(join(root, 'src/backend/ShoppingList.Api/local.settings.example.json'), 'utf8'))
  settings.Values.Auth__SigningKey = randomBytes(32).toString('base64')
  settings.Values.Push__VapidPublicKey = vapidPublic
  settings.Values.Push__VapidPrivateKey = vapidPrivate
  writeFileSync(apiSettings, JSON.stringify(settings, null, 2) + '\n')
  console.log('Created', apiSettings)
} else {
  console.log('Kept existing', apiSettings, '(use --force to regenerate)')
}

const webEnv = join(root, 'src/frontend/.env.local')
if (!existsSync(webEnv) || force) {
  const current = existsSync(apiSettings) ? JSON.parse(readFileSync(apiSettings, 'utf8')).Values.Push__VapidPublicKey : vapidPublic
  writeFileSync(webEnv, ['VITE_DEV_AUTH=true', `VITE_VAPID_PUBLIC_KEY=${current}`, 'VITE_GOOGLE_CLIENT_ID=', ''].join('\n'))
  console.log('Created', webEnv)
} else {
  console.log('Kept existing', webEnv)
}
