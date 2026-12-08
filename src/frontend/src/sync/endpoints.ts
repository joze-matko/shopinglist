import type { PublicKeyCredentialCreationOptionsJSON } from '@simplewebauthn/browser'
import { apiJson } from './api'
import type { ListRole } from '@/data/types'
import type { MemberDto } from './contracts'

export interface MeDto {
  userId: string
  displayName: string
  email: string
  isAdmin: boolean
  preferredLanguage: string | null
  registrationDate: string
}

export interface InvitationCreatedDto {
  token: string
  key: string
  expiresAt: string
}

export interface InvitationInfoDto {
  key: string
  kind: 'list' | 'household'
  targetId: string
  targetName: string
  invitedByName: string
  role: string
  expiresAt: string
  status: 'pending' | 'accepted' | 'rejected' | 'revoked' | 'expired'
  intendedForYou: boolean
}

export interface ActiveInvitationDto {
  key: string
  role: string
  recipientEmail: string | null
  createdAt: string
  expiresAt: string
}

export interface HouseholdDto {
  id: string
  name: string
  role: 'owner' | 'member'
  members: { userId: string; displayName: string; role: 'owner' | 'member'; joinedAt: string }[]
}

export interface NotificationSettingsDto {
  enabled: boolean
  itemsAdded: boolean
  listChanged: boolean
  tripCompleted: boolean
  invitations: boolean
  household: boolean
  mutedLists: string[]
}

export interface PreferencesDto {
  preferredLanguage: string | null
  categories: { id: string; name: string; icon: string; colour: string; order: number; isCustom: boolean }[] | null
  notifications: NotificationSettingsDto
}

export interface PublicConfigDto {
  vapidPublicKey: string
  registrationMode: 'Disabled' | 'Allowlist' | 'InvitationOnly' | 'Public'
  activeListPollSeconds: number
  dashboardPollSeconds: number
}

export interface TripDto {
  id: string
  listId: string
  listName: string
  completedAt: string
  completedBy: string | null
  completedByName: string | null
  itemCount: number
  totalMinor: number | null
  currency: string
  items: { name: string; quantityMilli: number; unit: string; priceMinor: number | null }[]
}

export interface AdminUserDto {
  userId: string
  displayName: string
  email: string
  role: 'User' | 'SystemAdmin'
  status: 'Active' | 'PendingApproval' | 'Disabled'
  registrationDate: string
  lastLoginDate: string | null
}

export interface AllowlistEntryDto {
  id: string
  email: string
  addedAt: string
  addedBy: string
  enabled: boolean
}

/** Mirrors PasskeyDto in Contracts/Dtos.cs. */
export interface PasskeyDto {
  id: string
  name: string | null
  createdAt: string
  lastUsedAt: string | null
  synced: boolean
}

/** Mirrors PasskeySetupLinkDto in Contracts/Dtos.cs. */
export interface PasskeySetupLinkDto {
  token: string
  email: string
  expiresAt: string
}

export interface AdminConfigDto {
  registrationMode: PublicConfigDto['registrationMode']
  limits: Record<string, number>
}

export interface AdminStatsDto {
  registeredUsers: number
  activeUsers: number
  pendingUsers: number
  disabledUsers: number
  allowlistEntries: number
}

const enc = encodeURIComponent

export const api = {
  me: () => apiJson<MeDto>('me'),
  deleteMe: () => apiJson<void>('me', { method: 'DELETE' }),
  exportMe: () => apiJson<unknown>('me/export'),
  publicConfig: () => apiJson<PublicConfigDto>('config/public'),

  passkeys: () => apiJson<PasskeyDto[]>('me/passkeys'),
  passkeyOptions: () => apiJson<{ challengeId: string; options: PublicKeyCredentialCreationOptionsJSON }>('me/passkeys/options', { method: 'POST' }),
  addPasskey: (body: { challengeId: string; credential: unknown; deviceName: string }) => apiJson<PasskeyDto>('me/passkeys', { method: 'POST', body }),
  deletePasskey: (id: string) => apiJson<void>(`me/passkeys/${enc(id)}`, { method: 'DELETE' }),

  members: (listId: string) => apiJson<MemberDto[]>(`lists/${enc(listId)}/members`),
  changeMemberRole: (listId: string, userId: string, role: ListRole) => apiJson<void>(`lists/${enc(listId)}/members/${enc(userId)}`, { method: 'PATCH', body: { role } }),
  removeMember: (listId: string, userId: string) => apiJson<void>(`lists/${enc(listId)}/members/${enc(userId)}`, { method: 'DELETE' }),
  createListInvitation: (listId: string, role: ListRole, recipientEmail: string | null) => apiJson<InvitationCreatedDto>(`lists/${enc(listId)}/invitations`, { method: 'POST', body: { role, recipientEmail } }),
  listInvitations: (listId: string) => apiJson<ActiveInvitationDto[]>(`lists/${enc(listId)}/invitations`),

  households: () => apiJson<HouseholdDto[]>('households'),
  createHousehold: (name: string) => apiJson<HouseholdDto>('households', { method: 'POST', body: { name } }),
  renameHousehold: (id: string, name: string) => apiJson<void>(`households/${enc(id)}`, { method: 'PATCH', body: { name } }),
  removeHouseholdMember: (id: string, userId: string) => apiJson<void>(`households/${enc(id)}/members/${enc(userId)}`, { method: 'DELETE' }),
  createHouseholdInvitation: (id: string, recipientEmail: string | null) => apiJson<InvitationCreatedDto>(`households/${enc(id)}/invitations`, { method: 'POST', body: { role: 'member', recipientEmail } }),

  pendingInvitations: () => apiJson<InvitationInfoDto[]>('invitations/pending'),
  previewInvitation: (token: string) => apiJson<InvitationInfoDto>('invitations/preview', { method: 'POST', body: { token } }),
  acceptInvitation: (ref: { token?: string; key?: string }) => apiJson<{ kind: 'list' | 'household'; targetId: string }>('invitations/accept', { method: 'POST', body: ref }),
  rejectInvitation: (ref: { token?: string; key?: string }) => apiJson<void>('invitations/reject', { method: 'POST', body: ref }),
  revokeInvitation: (key: string) => apiJson<void>(`invitations/${enc(key)}`, { method: 'DELETE' }),

  trips: (listId: string, continuation?: string) => apiJson<{ items: TripDto[]; continuation: string | null }>(`lists/${enc(listId)}/trips${continuation ? `?continuation=${enc(continuation)}` : ''}`),

  preferences: () => apiJson<PreferencesDto>('preferences'),
  updatePreferences: (patch: Partial<PreferencesDto>) => apiJson<PreferencesDto>('preferences', { method: 'PATCH', body: patch }),
  subscribePush: (body: { deviceId: string; endpoint: string; p256dh: string; auth: string; platform: string }) => apiJson<void>('push/subscriptions', { method: 'POST', body }),
  unsubscribePush: (deviceId: string) => apiJson<void>(`push/subscriptions/${enc(deviceId)}`, { method: 'DELETE' }),

  admin: {
    users: (continuation?: string) => apiJson<{ items: AdminUserDto[]; continuation: string | null }>(`manage/users${continuation ? `?continuation=${enc(continuation)}` : ''}`),
    updateUser: (userId: string, patch: { status?: AdminUserDto['status']; role?: AdminUserDto['role'] }) => apiJson<void>(`manage/users/${enc(userId)}`, { method: 'PATCH', body: patch }),
    allowlist: () => apiJson<AllowlistEntryDto[]>('manage/allowlist'),
    addAllowlist: (email: string) => apiJson<AllowlistEntryDto>('manage/allowlist', { method: 'POST', body: { email } }),
    removeAllowlist: (id: string) => apiJson<void>(`manage/allowlist/${enc(id)}`, { method: 'DELETE' }),
    passkeyLink: (id: string) => apiJson<PasskeySetupLinkDto>(`manage/allowlist/${enc(id)}/passkey-link`, { method: 'POST' }),
    configuration: () => apiJson<AdminConfigDto>('manage/configuration'),
    updateConfiguration: (patch: Partial<AdminConfigDto>) => apiJson<AdminConfigDto>('manage/configuration', { method: 'PATCH', body: patch }),
    stats: () => apiJson<AdminStatsDto>('manage/stats'),
  },
}
