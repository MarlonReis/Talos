# language: en
@Desktop @Evidence
Feature: Evidence retention
  The recording of an attempt is kept or dropped only after the last command and the whole cleanup have run.

  # The validation passes on screen. Only the command that runs after the application exits fails.
  @EVD-001
  Scenario: Cleanup fails after a successful validation
    Given video is retained on failure
    And document validation succeeds
    When an after-exit command fails
    Then the attempt fails
    And the recording is retained
    But no protected value appears in the evidence
