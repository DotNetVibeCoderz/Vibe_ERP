export type JsonRecord = { id: string; version?: number; [field: string]: any };
export type DocumentAction = "submit" | "approve" | "reject" | "post" | "cancel";
export interface BagusOptions {
  baseUrl: string;
  /** For integrations. Create a client under Administration, Users and roles. */
  clientId?: string; clientSecret?: string;
  userName?: string; password?: string;
  /** A token you already have. It is not renewed. */
  token?: string;
  maxRetries?: number;
  fetch?: typeof fetch;
}
/** Dates are "YYYY-MM-DD". */
export interface Period { from?: string; to?: string }
export interface ListOptions extends Period { search?: string; take?: number; cursor?: string; filters?: Record<string, string | number | boolean> }
export interface RecordPage { items: JsonRecord[]; nextCursor: string | null; total: number | null }
export interface BagusFile { name: string; contentType: string; data: Uint8Array }
export interface ImportResult { rows: number; created: number; updated: number; applied: boolean; errors: { row: number; column?: string; message: string }[] }
export interface TableModel { title: string; columns: { name: string; label: string; numeric: boolean }[]; rows: any[][] }
export interface DashboardModel { title: string; from: string; to: string; kpis: { label: string; value: number; change?: number | null }[]; charts: { title: string; kind: string; categories: string[]; series: { name: string; values: number[] }[] }[]; tables: TableModel[] }
export declare class BagusError extends Error { status: number; code: string; traceId?: string }
export declare class BagusClient {
  constructor(options: BagusOptions);
  list(type: string, options?: ListOptions): Promise<RecordPage>;
  /** Reads every page as you iterate. */
  all(type: string, options?: ListOptions): AsyncGenerator<JsonRecord>;
  get(type: string, id: string): Promise<JsonRecord>;
  create(type: string, record: object, options?: { idempotencyKey?: string }): Promise<JsonRecord>;
  /** Send the record's version to detect changes made by others. */
  update(type: string, id: string, record: object): Promise<JsonRecord>;
  deactivate(type: string, id: string): Promise<void>;
  act(type: string, id: string, action: DocumentAction, reason?: string): Promise<JsonRecord>;
  convert(type: string, id: string, target: string): Promise<JsonRecord>;
  export(type: string, format?: "xlsx" | "csv"): Promise<BagusFile>;
  import(type: string, fileName: string, data: BlobPart, options?: { dryRun?: boolean }): Promise<ImportResult>;
  report(key: string, period?: Period): Promise<TableModel>;
  exportReport(key: string, format?: "xlsx" | "pdf" | "csv", period?: Period): Promise<BagusFile>;
  dashboard(key: string, period?: Period): Promise<DashboardModel>;
  exportDashboard(key: string, format?: "pdf" | "xlsx", period?: Period): Promise<BagusFile>;
  /** Calls a function of the ERP or of a plugin. */
  call<T = any>(name: string, input?: object): Promise<T>;
  request<T = any>(method: string, path: string, body?: object, options?: { idempotencyKey?: string }): Promise<T>;
}
