# language: en
@Identity
Feature: Test attempt identity
  As a test author
  I want every attempt to have a safe and valid identity
  So that no process is started for a request that cannot be traced

  Rule: An attempt number is a positive integer

    @ID-001
    Scenario: Reject a non-positive attempt number
      Given a run with a valid case identifier
      When I request attempt number 0
      Then the attempt is rejected
      And no process is started

    Scenario Outline: Reject <number> as an attempt number
      Given a run with a valid case identifier
      When I request attempt number <number>
      Then the attempt is rejected
      And no process is started

      Examples: Non-positive numbers
        | caseId | number      |
        | ID-002 | -1          |
        | ID-004 | -2147483648 |

    @ID-003
    Scenario: Accept the first attempt
      Given a run with a valid case identifier
      When I request attempt number 1
      Then the attempt is accepted
      And the process is started once
