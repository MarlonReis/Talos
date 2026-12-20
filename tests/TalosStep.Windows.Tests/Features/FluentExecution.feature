# language: en
@Fluent
Feature: Fluent scenario execution
  As a test author
  I want a plan to run once and to observe a slow response without repeating my action
  So that a delayed result never causes a second click

  Rule: A step is sent once and observed until the deadline

    @FLU-001
    Scenario: A delayed response does not cause a second click
      Given the validation result takes three checks to appear
      When I run the scenario
      Then the validation action is sent exactly once
      And the result is observed before the deadline
