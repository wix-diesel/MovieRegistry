import { afterEach, describe, expect, it, vi } from 'vitest'
import {
  captureInvitationToken, claimInvitationToken, clearInvitationToken, getInvitationToken, getInvitationTokenIssue,
  rememberInvitationRedirect,
} from '../../src/auth/invitationToken'

const fakeToken = 'A'.repeat(43)
const redirectKey = 'movie-registry-invitation-redirect'

afterEach(() => {
  clearInvitationToken()
  window.history.replaceState(null, '', '/')
  vi.restoreAllMocks()
})

describe('invitationToken', () => {
  it('scrubs the entry before routing and only stores the token while redirecting', () => {
    window.history.replaceState({ index: 1 }, '', `/invite/accept?returnTo=//example.invalid#token=${fakeToken}`)
    const historyLength = window.history.length

    captureInvitationToken()

    expect(window.location.pathname + window.location.search + window.location.hash).toBe('/invite/accept')
    expect(window.history.state).toEqual({ index: 1 })
    expect(window.history.length).toBe(historyLength)
    expect(getInvitationToken()).toBe(fakeToken)
    expect(sessionStorage.getItem(redirectKey)).toBeNull()

    rememberInvitationRedirect()
    expect(sessionStorage.getItem(redirectKey)).not.toBeNull()
    window.history.replaceState(null, '', '/login')
    captureInvitationToken()
    expect(getInvitationToken()).toBe(fakeToken)
    expect(sessionStorage.getItem(redirectKey)).toBeNull()

    captureInvitationToken()
    expect(getInvitationToken()).toBeNull()
  })

  it('scrubs duplicate and invalid values without accepting a query token', () => {
    window.history.replaceState(null, '', `/invite/accept?token=${fakeToken}#token=${fakeToken}&token=bad`)
    captureInvitationToken()
    expect(window.location.search + window.location.hash).toBe('')
    expect(getInvitationToken()).toBeNull()
    expect(getInvitationTokenIssue('first')).toContain('招待リンクが無効です')
  })

  it('discards an expired token on return and clears a pending token on unrelated loads', () => {
    window.history.replaceState(null, '', `/invite/accept#token=${fakeToken}`)
    captureInvitationToken()
    rememberInvitationRedirect()
    vi.spyOn(Date, 'now').mockReturnValue(Date.now() + 600_001)

    window.history.replaceState(null, '', '/login')
    captureInvitationToken()
    expect(getInvitationToken()).toBeNull()
    expect(sessionStorage.getItem(redirectKey)).toBeNull()

    window.history.replaceState(null, '', `/invite/accept#token=${fakeToken}`)
    captureInvitationToken()
    rememberInvitationRedirect()
    window.history.replaceState(null, '', '/movies')
    captureInvitationToken()
    expect(getInvitationToken()).toBeNull()
    expect(sessionStorage.getItem(redirectKey)).toBeNull()
  })

  it('keeps a submitted invitation with the same Firebase account', () => {
    window.history.replaceState(null, '', `/invite/accept#token=${fakeToken}`)
    captureInvitationToken()
    expect(claimInvitationToken('first')).toBe(fakeToken)
    expect(getInvitationToken('first')).toBe(fakeToken)
    expect(getInvitationTokenIssue('first')).toBeNull()
    expect(claimInvitationToken('other')).toBeNull()
    expect(getInvitationTokenIssue('other')).toContain('この招待を開いたアカウントで')
    rememberInvitationRedirect()
    expect(sessionStorage.getItem(redirectKey)).toBeNull()
  })
})
