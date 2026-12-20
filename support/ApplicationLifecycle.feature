# language: en
@Desktop @Lifecycle
Feature: Prepare dependencies and run commands after the tested application exits
  As a test engineer
  I want each test run to start with its prerequisites ready
  So that the application can run against a predictable environment

  Background:
    Given a new test attempt with an empty event log

  Rule: The application starts only after all prerequisites succeed

    Scenario Outline: Wait for a dependency using <policy>
      Given a setup script that exits successfully
      And a dependency that opens its main window after 1 second
      When I start the test with the "<policy>" policy
      Then the application starts exactly once
      And the start event follows "<signal>"

      Examples:
        | policy            | signal                         |
        | fixed delay of 3s | 3 seconds of dependency uptime |
        | window within 10s | the expected window appearing  |

    Scenario: A dependency does not become ready
      Given an owned dependency without the expected window
      When the readiness deadline expires
      Then the application never starts
      And no after-exit command runs
      But the owned dependency is released

  Rule: After-exit commands run in registration order

    Scenario: A failed test is followed by two commands
      Given a running application and these after-exit commands
        | order | command      |
        | 1     | export.exe   |
        | 2     | finalize.exe |
      When the test fails and the application exits
      Then both commands run once in the given order after exit
      And the original test failure remains the primary result
