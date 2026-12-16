package com.gravicode.bagus;

/** The server refused a request. {@link #code()} is stable; the message is for people. */
public final class BagusException extends RuntimeException {
    private static final long serialVersionUID = 1L;
    private final int status;
    private final String code;
    private final String traceId;

    BagusException(int status, String code, String message, String traceId) { super(message); this.status = status; this.code = code; this.traceId = traceId; }

    public int status() { return status; }
    public String code() { return code; }
    public String traceId() { return traceId; }
}
