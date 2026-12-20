# language: en
@Mutation
Feature: Mutation detection
  As a maintainer
  I want to know whether my tests notice a real change in behavior
  So that a passing suite means the behavior is checked

  Rule: A boundary change must be detected

    @MUT-001
    Scenario: A boundary mutation must be detected
      Given the original validator rejects attempt number 0
      And a test checks attempt number 0
      When the lower bound changes to accept zero
      Then the boundary test fails on the mutant
      And the same test passes on the original build
      And the mutant is reported as Killed by that test

    @MUT-002
    Scenario: A boundary change that no test checks survives
      Given the original validator rejects attempt number 0
      And no test checks attempt number 0
      When the lower bound changes to accept zero
      Then the mutant is reported as Survived
      And the campaign does not pass

  Rule: Only a reproducible failure kills a mutant

    @MUT-003
    Scenario: A failure that does not repeat does not kill
      Given the original validator rejects attempt number 0
      And a test checks attempt number 0
      When the lower bound changes to accept zero
      But the failure does not repeat on a second run
      Then the mutant is reported as InfrastructureError
      And the campaign does not pass

    @MUT-004
    Scenario: A run that exceeds its time limit does not kill
      Given the original validator rejects attempt number 0
      And a test checks attempt number 0
      When the lower bound changes to accept zero
      But the run exceeds its time limit
      Then the mutant is reported as Timeout
      And the campaign does not pass

    @MUT-005
    Scenario: A campaign that did not run every mutant does not pass
      Given the original validator rejects attempt number 0
      And a test checks attempt number 0
      When only part of the inventory is executed
      Then the campaign does not pass
