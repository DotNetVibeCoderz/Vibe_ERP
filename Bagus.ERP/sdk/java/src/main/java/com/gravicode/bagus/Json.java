package com.gravicode.bagus;

import java.math.BigDecimal;
import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

/** Small JSON reader and writer, so the client needs no library. Objects are maps, arrays are lists, numbers are BigDecimal. */
public final class Json {
    private final String s;
    private int i;

    private Json(String s) { this.s = s; }

    public static Object parse(String text) {
        Json p = new Json(text);
        Object v = p.value(0);
        p.space();
        if (p.i != text.length()) throw p.error();
        return v;
    }

    @SuppressWarnings("unchecked")
    public static Map<String, Object> object(String text) { return (Map<String, Object>) parse(text); }

    public static String write(Object v) { StringBuilder b = new StringBuilder(); write(v, b); return b.toString(); }

    private static void write(Object v, StringBuilder b) {
        if (v == null || v instanceof Boolean || v instanceof Number) b.append(v instanceof BigDecimal d ? d.toPlainString() : String.valueOf(v));
        else if (v instanceof Map<?, ?> m) {
            b.append('{');
            String sep = "";
            for (Map.Entry<?, ?> e : m.entrySet()) { b.append(sep); write(String.valueOf(e.getKey()), b); b.append(':'); write(e.getValue(), b); sep = ","; }
            b.append('}');
        } else if (v instanceof Iterable<?> l) {
            b.append('[');
            String sep = "";
            for (Object o : l) { b.append(sep); write(o, b); sep = ","; }
            b.append(']');
        } else {
            b.append('"');
            for (char c : v.toString().toCharArray()) {
                if (c == '"' || c == '\\') b.append('\\').append(c);
                else if (c < 0x20) b.append(String.format("\\u%04x", (int) c));
                else b.append(c);
            }
            b.append('"');
        }
    }

    private IllegalArgumentException error() { return new IllegalArgumentException("Invalid JSON at position " + i); }
    private void space() { while (i < s.length() && s.charAt(i) <= ' ') i++; }
    private char next() { if (i >= s.length()) throw error(); return s.charAt(i++); }
    private void expect(char c) { space(); if (next() != c) { i--; throw error(); } }
    private boolean take(char c) { space(); if (i < s.length() && s.charAt(i) == c) { i++; return true; } return false; }
    private Object word(String w, Object v) { if (!s.startsWith(w, i)) throw error(); i += w.length(); return v; }

    private Object value(int depth) {
        if (depth > 200) throw error();
        space();
        if (i >= s.length()) throw error();
        switch (s.charAt(i)) {
            case '{': {
                i++;
                Map<String, Object> m = new LinkedHashMap<>();
                if (take('}')) return m;
                do { space(); String k = string(); expect(':'); m.put(k, value(depth + 1)); } while (take(','));
                expect('}');
                return m;
            }
            case '[': {
                i++;
                List<Object> l = new ArrayList<>();
                if (take(']')) return l;
                do l.add(value(depth + 1)); while (take(','));
                expect(']');
                return l;
            }
            case '"': return string();
            case 't': return word("true", true);
            case 'f': return word("false", false);
            case 'n': return word("null", null);
            default: {
                int start = i;
                while (i < s.length() && "+-.eE0123456789".indexOf(s.charAt(i)) >= 0) i++;
                try { return new BigDecimal(s.substring(start, i)); } catch (NumberFormatException e) { throw error(); }
            }
        }
    }

    private String string() {
        expect('"');
        StringBuilder b = new StringBuilder();
        for (char c = next(); c != '"'; c = next()) {
            if (c != '\\') { b.append(c); continue; }
            char e = next();
            switch (e) {
                case 'n' -> b.append('\n');
                case 't' -> b.append('\t');
                case 'r' -> b.append('\r');
                case 'b' -> b.append('\b');
                case 'f' -> b.append('\f');
                case 'u' -> { if (i + 4 > s.length()) throw error(); b.append((char) Integer.parseInt(s.substring(i, i + 4), 16)); i += 4; }
                default -> b.append(e);
            }
        }
        return b.toString();
    }
}
