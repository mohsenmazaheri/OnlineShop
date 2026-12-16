// @vitest-environment jsdom
import { cleanup, render } from "@testing-library/react";
import { StrictMode } from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { NotFoundBeacon } from "./NotFoundBeacon";

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
  window.history.replaceState({}, "", "/");
});

describe("NotFoundBeacon", () => {
  it("reports the address once, even under StrictMode", () => {
    const fetchMock = vi.fn().mockResolvedValue(new Response(null, { status: 204 }));
    vi.stubGlobal("fetch", fetchMock);
    window.history.replaceState({}, "", "/fa/p/9/old?x=1");
    render(
      <StrictMode>
        <NotFoundBeacon />
      </StrictMode>,
    );
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(JSON.parse((fetchMock.mock.calls[0][1] as RequestInit).body as string)).toEqual({ path: "/fa/p/9/old", referrer: null });
  });
});
