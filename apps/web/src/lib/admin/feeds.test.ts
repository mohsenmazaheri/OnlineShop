import { describe, expect, it } from "vitest";
import { addressesByLocale, feedKeys, feedState, feedsRequest, isFeedKey, type FeedView } from "./feeds";

const feed = (key: string, on = true, available = true): FeedView => ({ key, name: key, market: "Any", kind: "File", on, available, addresses: [] });

describe("feeds", () => {
  it("knows the four feeds", () => {
    expect(feedKeys).toEqual(["google", "meta", "torob", "emalls"]);
    expect(isFeedKey("torob")).toBe(true);
    expect(isFeedKey("bing")).toBe(false);
  });

  it("sends the unticked feeds as off", () => {
    const form = new FormData();
    form.set("feed-google", "on");
    expect(feedsRequest([feed("google"), feed("meta"), feed("torob")], form)).toEqual({ off: ["meta", "torob"] });
  });

  it("tells off, unavailable and on apart", () => {
    expect(feedState(feed("google", false, false))).toBe("off");
    expect(feedState(feed("torob", true, false))).toBe("unavailable");
    expect(feedState(feed("google"))).toBe("on");
  });

  it("groups file addresses by language in the API's order", () => {
    const groups = addressesByLocale([
      { locale: "fa", currency: "IRR", url: "a" },
      { locale: "fa", currency: "IRT", url: "b" },
      { locale: "en", currency: "IRR", url: "c" },
    ]);
    expect(groups.map((g) => [g.locale, g.addresses.map((a) => a.url)])).toEqual([["fa", ["a", "b"]], ["en", ["c"]]]);
  });
});
