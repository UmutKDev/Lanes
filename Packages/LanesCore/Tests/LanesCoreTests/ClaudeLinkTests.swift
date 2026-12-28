import Foundation
import XCTest
@testable import LanesCore

final class ClaudeLinkTests: XCTestCase {
    func link(_ string: String) -> ClaudeLink? {
        ClaudeLink(url: URL(string: string)!)
    }

    func testSignInLinksAreNeverForwarded() throws {
        for string in [
            "claude://login/google-auth?code=abc",
            "claude://claude.ai/magic-link#token",
            "https://claude.ai/magic-link#token",
            "claude://claude.ai/sso-callback?code=1",
            "claude://claude.ai/login",
        ] {
            let parsed = try XCTUnwrap(link(string), string)
            XCTAssertEqual(parsed.kind, .signIn, string)
            XCTAssertTrue(parsed.mustNotForward, string)
            XCTAssertFalse(parsed.isRoutable, string)
        }
    }

    func testOAuthCallbackGoesBackToItsOwnInstance() throws {
        let parsed = try XCTUnwrap(link("claude://claude.ai/mcp-auth-callback/sdk?code=x&state=y"))
        XCTAssertEqual(parsed.kind, .oauthCallback)
        XCTAssertTrue(parsed.mustNotForward)
    }

    func testRoutableLinks() {
        XCTAssertEqual(link("claude://claude.ai/new?q=merhaba%20d%C3%BCnya")?.kind, .routable(.newChat(prompt: "merhaba dünya")))
        XCTAssertEqual(link("claude://claude.ai/new")?.kind, .routable(.newChat(prompt: nil)))
        XCTAssertEqual(link("claude://claude.ai/code/new")?.kind, .routable(.newCodeSession))
        XCTAssertEqual(link("claude://code/new")?.kind, .routable(.newCodeSession))
        XCTAssertEqual(link("claude://claude.ai/code/continue?session=s1")?.kind, .routable(.continueCodeSession(sessionID: "s1")))
        XCTAssertEqual(link("claude://claude.ai/code/needs-input")?.kind, .routable(.codeNeedsInput))
        XCTAssertEqual(link("claude://claude.ai/resume?session=s2")?.kind, .routable(.resume(sessionID: "s2")))
        XCTAssertEqual(link("claude://claude.ai/cowork/tasks/7")?.kind, .routable(.cowork(path: "tasks/7")))
        XCTAssertEqual(link("claude://claude.ai/settings/connectors")?.kind, .routable(.settings(path: "connectors")))
        XCTAssertEqual(link("https://claude.ai/new?q=x")?.isRoutable, true)
        XCTAssertEqual(link("claude://claude.ai/chat/0f3a")?.kind, .routable(.openPage(path: "chat/0f3a")))
        XCTAssertEqual(link("claude://claude.ai/project/p1")?.kind, .routable(.openPage(path: "project/p1")))
        XCTAssertEqual(LinkRules.LinkKind(.openPage(path: "chat/0f3a")), .resume)
    }

    func testAccountPagesOfTheClaudeApp() {
        XCTAssertEqual(link("claude://claude.ai/directory/vercel")?.kind, .routable(.openPage(path: "directory/vercel")))
        XCTAssertEqual(link("claude://claude.ai/customize")?.kind, .routable(.openPage(path: "customize")))
        XCTAssertEqual(link("claude://claude.ai/tasks")?.kind, .routable(.openPage(path: "tasks")))
        XCTAssertEqual(link("claude://claude.ai/scheduled-task/t1")?.kind, .routable(.openPage(path: "scheduled-task/t1")))
        XCTAssertEqual(link("claude://claude.ai/admin-settings/connectors")?.kind, .routable(.settings(path: "admin-settings/connectors")))
    }

    func testNonRoutableClaudeLinksGoBackToTheStarter() throws {
        XCTAssertTrue(try XCTUnwrap(link("claude://claude.ai/mcp-auth-callback/sdk?code=x&state=y")).goesBackToStarter)
        XCTAssertTrue(try XCTUnwrap(link("claude://login/google-auth?code=abc")).goesBackToStarter)
        XCTAssertTrue(try XCTUnwrap(link("claude://claude.ai/something-new")).goesBackToStarter)
        XCTAssertFalse(try XCTUnwrap(link("claude://claude.ai/new")).goesBackToStarter)
        XCTAssertFalse(try XCTUnwrap(link("claude://claude.ai/something-new")).mustNotForward)
    }

    func testUnknownAndForeignLinks() {
        XCTAssertEqual(link("claude://claude.ai/something-new")?.kind, .unknown)
        XCTAssertEqual(link("claude://claude.ai/code/other")?.kind, .unknown)
        XCTAssertEqual(link("claude://claude.ai/chat")?.kind, .unknown)
        XCTAssertEqual(link("claude://")?.kind, .unknown)
        XCTAssertEqual(link("claude://claude.ai/")?.kind, .unknown)
        XCTAssertNil(link("https://example.com/new"))
        XCTAssertNil(link("mailto:someone@example.com"))
    }

    func testOnlyRoutableLinksAreHandedOn() {
        func handling(_ string: String) -> LinkHandling {
            ClaudeLink.handling(for: URL(string: string)!)
        }
        XCTAssertEqual(handling("claude://claude.ai/new?q=x"), .openWithClaude)
        XCTAssertEqual(handling("claude://code/new"), .openWithClaude)
        XCTAssertEqual(handling("claude://claude.ai/settings/connectors"), .openWithClaude)
        XCTAssertEqual(handling("claude://login/google-auth?code=abc"), .holdBack)
        XCTAssertEqual(handling("claude://claude.ai/mcp-auth-callback/sdk?code=x&state=y"), .holdBack)
        // A sign-in link in a form `classify` does not know yet.
        XCTAssertEqual(handling("claude://claude.ai/signin-callback?code=abc"), .holdBack)
        XCTAssertEqual(handling("claude://"), .holdBack)
        XCTAssertEqual(handling("https://example.com/new"), .holdBack)
    }

    func testCaseInsensitivity() {
        XCTAssertEqual(link("CLAUDE://Claude.AI/Magic-Link#x")?.kind, .signIn)
    }
}
