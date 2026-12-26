import apiClient from './client'
import type { PagedResponse, SortDir } from './pagination'

export type ArtifactIntegrityStatus = 'Unverified' | 'Verified' | 'Failed'

export interface Artifact {
  id: string
  name?: string
  fileName?: string
  jobId: string
  size: number
  type?: 'filesystem' | 'postgres' | 'mysql'
  createdAt: string
  expiresAt?: string
  downloadUrl?: string
  objectKey?: string
  checksum?: string
  integrityStatus?: ArtifactIntegrityStatus
  lastVerifiedAt?: string | null
}

export interface ArtifactVerifyResult {
  id: string
  integrityStatus: ArtifactIntegrityStatus
  lastVerifiedAt?: string | null
}

export async function getArtifacts(): Promise<Artifact[]> {
  const response = await apiClient.get('/api/backupartifacts')
  return response.data
}

export type ArtifactSortKey = 'createdAt' | 'size' | 'fileName'

export interface ArtifactsPageParams {
  page: number
  pageSize: number
  sortBy?: ArtifactSortKey
  sortDir?: SortDir
}

export async function getArtifactsPage(params: ArtifactsPageParams): Promise<PagedResponse<Artifact>> {
  const response = await apiClient.get('/api/backupartifacts', { params })
  return response.data
}

export async function getArtifactById(artifactId: string): Promise<Artifact> {
  const response = await apiClient.get(`/api/backupartifacts/${artifactId}`)
  return response.data
}

export async function getArtifactsByJob(jobId: string): Promise<Artifact[]> {
  const response = await apiClient.get(`/api/backupartifacts/job/${jobId}`)
  return response.data
}

export async function downloadArtifact(artifactId: string): Promise<Blob> {
  const response = await apiClient.get(`/api/backupartifacts/${artifactId}/download`, {
    responseType: 'blob',
  })
  return response.data
}

export async function verifyArtifact(artifactId: string): Promise<ArtifactVerifyResult> {
  const response = await apiClient.post(`/api/backupartifacts/${artifactId}/verify`)
  return response.data
}

interface RestoreDestination {
  source: string
  isLegacy: boolean
  isDatabase: boolean
}

export async function getRestoreDestination(id: string): Promise<RestoreDestination> {
  const response = await apiClient.get(`/api/restore/v2/destination/${id}`)
  return response.data
}

export interface RestoreRequest {
  expectedSource?: string
  artifactId: string
  targetAgentId?: string
  targetName?: string
  dryRun: boolean
  force: boolean
}

export interface RestoreStatus {
  id: string
  status: 'pending' | 'running' | 'completed' | 'failed'
  progress?: number
  bytesTotal?: number
  bytesDone?: number
  logTail?: string
  etaSeconds?: number
}

export async function requestRestore(body: RestoreRequest): Promise<{ restoreJobId: string }> {
  const response = await apiClient.post('/api/restore/v2', body)
  return response.data
}

export async function getRestoreStatus(id: string): Promise<RestoreStatus> {
  const response = await apiClient.get(`/api/restore/${id}/status`)
  return response.data
}
