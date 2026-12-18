import { ApiError, type ApiRequest } from '../../shared/api'

export async function getAccountProfile(api: ApiRequest, register: boolean) {
  try {
    return await api<{ id: string; ownsOrganization: boolean }>('/me')
  } catch (error) {
    if (!(error instanceof ApiError) || error.status !== 404 ||
      error.problemType !== 'urn:identity:errors:user-inaccessible' || !register)
      throw error
    return api<{ id: string; ownsOrganization: boolean }>('/me/registration', { method: 'POST' })
  }
}
