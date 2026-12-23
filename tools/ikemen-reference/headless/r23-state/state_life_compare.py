"""Recompute the shared native comparison on the LifeAdd fixtures."""
import sys

from state_compare import main
import state_life_matrix
import state_life_witness

if __name__ == "__main__":
    sys.exit(main(state_life_matrix, state_life_witness, "r23statelife"))
