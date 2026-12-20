# language: en
@Coverage
Feature: Exact coverage
  As a maintainer
  I want the coverage check to name every uncovered line and decision outcome
  So that no result depends on rounding

  Rule: A partial result is a failure

    @COV-001
    Scenario: A decision is only partially exercised
      Given every executable line was reached
      But one conditional outcome was never taken
      When I evaluate the coverage reports
      Then the quality check fails
      And the uncovered outcome is identified

    @COV-002
    Scenario: One line out of ten thousand is missed
      Given 9999 of 10000 lines were reached
      When I evaluate the coverage reports
      Then the quality check fails
      And the uncovered line is identified

    @COV-003
    Scenario: A module binary is absent from the report
      Given the report does not list one production module
      When I evaluate the coverage reports
      Then the quality check fails
      And the missing module is identified

    @COV-004
    Scenario: A report with no modules
      Given the report contains no modules
      When I evaluate the coverage reports
      Then the quality check fails with code COV004

  Rule: A complete measurement passes

    @COV-005
    Scenario: Everything is covered
      Given every executable line was reached
      And every conditional outcome was taken
      When I evaluate the coverage reports
      Then the quality check passes
      And no gap is listed
