// Backend DTO'larının TypeScript karşılıkları

export type CaseStatus = 'Open' | 'InProgress' | 'Closed' | 'Archived';
export type CasePriority = 'Low' | 'Medium' | 'High' | 'Critical';
export type AnalysisStatus = 'Pending' | 'Analyzing' | 'Completed' | 'Failed' | 'Cancelled';
export type IntegrityStatus = 'Unverified' | 'Verified' | 'Tampered' | 'Missing';
export type Severity = 'Info' | 'Low' | 'Medium' | 'High' | 'Critical';

export interface CaseSummary {
  id: number;
  caseNumber: string;
  title: string;
  description: string;
  status: CaseStatus;
  priority: CasePriority;
  investigator: string;
  tags: string[];
  createdAt: string;
  updatedAt: string;
  archivedAt: string | null;
  isDemo: boolean;
  evidenceCount: number;
  logFileCount: number;
  noteCount: number;
  anomalyCount: number;
}

export interface CaseNote {
  id: number;
  author: string;
  content: string;
  createdAt: string;
}

export interface Evidence {
  id: number;
  caseId: number;
  originalFileName: string;
  claimedExtension: string;
  sizeBytes: number;
  acquisitionSha256: string;
  acquisitionMd5: string;
  verificationSha256: string | null;
  detectedType: string | null;
  detectedMime: string | null;
  detectedCategory: string | null;
  signatureRecognized: boolean;
  extensionMismatch: boolean;
  potentiallyDangerous: boolean;
  magicBytesHex: string | null;
  entropy: number | null;
  printableStringCount: number | null;
  acquiredAt: string;
  clientLastModified: string | null;
  fsCreatedUtc: string | null;
  fsModifiedUtc: string | null;
  fsAccessedUtc: string | null;
  embeddedTimestamp: string | null;
  embeddedTimestampSource: string | null;
  status: AnalysisStatus;
  analysisError: string | null;
  analysisDurationMs: number | null;
  analyzedAt: string | null;
  integrity: IntegrityStatus;
  lastVerifiedAt: string | null;
}

export interface StructureField { name: string; value: string }
export interface PeSection { name: string; virtualAddress: number; virtualSize: number; rawOffset: number; rawSize: number }
export interface ArchiveEntry { name: string; size: number; compressedSize: number; lastWriteUtc: string | null }
export interface FileStructure {
  format: string;
  fields: StructureField[];
  sections: PeSection[];
  archiveEntries: ArchiveEntry[];
  warnings: string[];
  embeddedTimestamp: string | null;
  embeddedTimestampSource: string | null;
  refinedType: string | null;
}

export interface IntegrityCheck {
  id: number;
  checkedAt: string;
  expectedSha256: string;
  actualSha256: string | null;
  match: boolean;
  durationMs: number;
  trigger: string;
}

export interface EvidenceDetail {
  evidence: Evidence;
  caseNumber: string;
  structure: FileStructure | null;
  integrityChecks: IntegrityCheck[];
  signatureExplanation: string;
}

export interface VerifyResult {
  evidenceId: number;
  integrity: IntegrityStatus;
  expectedSha256: string;
  actualSha256: string | null;
  match: boolean;
  durationMs: number;
}

export interface LogFile {
  id: number;
  caseId: number;
  fileName: string;
  format: string;
  sizeBytes: number;
  sha256: string;
  totalLines: number;
  parsedLines: number;
  flaggedCount: number;
  importedAt: string;
  parseDurationMs: number;
}

export interface LogEntry {
  id: number;
  logFileId: number;
  lineNumber: number;
  timestamp: string;
  eventType: string;
  eventCode: string | null;
  host: string | null;
  process: string | null;
  sourceIp: string | null;
  userName: string | null;
  message: string;
  severity: Severity;
  flags: string[];
}

export interface Paged<T> { items: T[]; page: number; pageSize: number; totalCount: number }
export interface CountItem { key: string; count: number }
export interface HourBucket { hour: number; count: number; flagged: number; offHours: boolean }
export interface DayBucket { day: string; count: number; flagged: number }

export interface LogStats {
  total: number;
  flagged: number;
  failedLogins: number;
  uniqueIps: number;
  uniqueUsers: number;
  firstEvent: string | null;
  lastEvent: string | null;
  byType: CountItem[];
  byFlag: CountItem[];
  bySeverity: CountItem[];
  byHour: HourBucket[];
  byDay: DayBucket[];
  topIps: CountItem[];
  topUsers: CountItem[];
}

export interface Report {
  id: number;
  caseId: number;
  fileName: string;
  sha256: string;
  sizeBytes: number;
  pageCount: number;
  createdAt: string;
}

export interface CaseDetail {
  case: CaseSummary;
  notes: CaseNote[];
  evidence: Evidence[];
  logFiles: LogFile[];
  reports: Report[];
}

export interface Finding {
  severity: Severity;
  category: string;
  title: string;
  detail: string;
  relatedIp: string | null;
  relatedUser: string | null;
  evidenceId: number | null;
}

export interface Activity {
  id: number;
  timestamp: string;
  level: 'INFO' | 'WARN' | 'ERROR';
  category: string;
  message: string;
  caseId: number | null;
}

export interface DashboardTotals {
  totalCases: number;
  activeCases: number;
  archivedCases: number;
  demoCases: number;
  evidenceCount: number;
  analyzedFiles: number;
  verifiedEvidence: number;
  tamperedEvidence: number;
  pendingAnalyses: number;
  anomalies: number;
  logEntries: number;
  logFiles: number;
  reports: number;
  bytesAnalyzed: number;
}

export interface Dashboard {
  totals: DashboardTotals;
  recentCases: CaseSummary[];
  activity: Activity[];
  anomaliesByType: CountItem[];
  evidenceByCategory: CountItem[];
  casesByStatus: CountItem[];
  eventsByDay: DayBucket[];
  severityBreakdown: CountItem[];
  runningJobs: number;
}

export interface HexRow { offset: number; hex: string[]; ascii: string }
export interface HexPage { offset: number; length: number; fileSize: number; bytesPerRow: number; rows: HexRow[] }
export interface ExtractedString { offset: number; value: string }
export interface SearchHit { offset: number; context: string }

export interface TimelineEvent {
  id: string;
  timestamp: string;
  source: 'evidence' | 'log' | 'note' | 'integrity' | 'archive';
  type: string;
  title: string;
  detail: string;
  severity: Severity;
  ip: string | null;
  user: string | null;
  evidenceId: number | null;
  logEntryId: number | null;
  tags: string[];
  keywords: string[];
}

export interface TimelineBucket { start: string; count: number; critical: number }
export interface TimelineResult {
  events: TimelineEvent[];
  totalBeforeLimit: number;
  start: string | null;
  end: string | null;
  histogram: TimelineBucket[];
}
export interface RelatedEvent { event: TimelineEvent; reasons: string[]; score: number }

export type JobState = 'Running' | 'Completed' | 'Failed' | 'Cancelled';
export interface Job {
  id: string;
  kind: string;
  description: string;
  caseId: number | null;
  state: JobState;
  processed: number;
  total: number;
  percent: number;
  message: string | null;
  startedAt: string;
  finishedAt: string | null;
}

export interface ChallengeSummary {
  id: string;
  title: string;
  codename: string;
  difficulty: string;
  category: string;
  estimatedMinutes: number;
  summary: string;
  totalPoints: number;
  earned: number;
  solvedTasks: number;
  taskCount: number;
  status: 'NotStarted' | 'InProgress' | 'Completed';
  linkedCaseId: number | null;
}

export interface ChallengeOverview { challenges: ChallengeSummary[]; totalScore: number; maxScore: number; rank: string }
export interface ChallengeFile { name: string; size: number; sha256: string; kind: 'log' | 'evidence'; description: string }
export interface ChallengeTask {
  id: string;
  question: string;
  points: number;
  answerFormat: string;
  solved: boolean;
  wrongAttempts: number;
  hintUsed: boolean;
  hint: string | null;
  earned: number;
  explanation: string | null;
  solvedAnswer: string | null;
}
export interface ChallengeDetail {
  summary: ChallengeSummary;
  briefing: string;
  objectives: string[];
  recommendedTools: string[];
  files: ChallengeFile[];
  tasks: ChallengeTask[];
}
export interface SubmitResult {
  correct: boolean;
  alreadySolved: boolean;
  pointsAwarded: number;
  wrongAttempts: number;
  message: string;
  explanation: string | null;
}
