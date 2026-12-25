// SPDX-License-Identifier: MIT
pragma solidity ^0.8.28;

/// @dev Test-only Merkle tree builder with OpenZeppelin-compatible sorted-pair hashing.
///      An odd node at any level is promoted unchanged to the next level.
library MerkleBuilder {
    function hashPair(bytes32 a, bytes32 b) internal pure returns (bytes32) {
        return a < b ? keccak256(abi.encodePacked(a, b)) : keccak256(abi.encodePacked(b, a));
    }

    function root(bytes32[] memory leaves) internal pure returns (bytes32) {
        require(leaves.length > 0, "empty");
        bytes32[] memory level = leaves;
        while (level.length > 1) {
            level = _next(level);
        }
        return level[0];
    }

    function proof(bytes32[] memory leaves, uint256 index)
        internal
        pure
        returns (bytes32[] memory)
    {
        require(index < leaves.length, "index");
        bytes32[] memory tmp = new bytes32[](64);
        uint256 count;
        bytes32[] memory level = leaves;
        uint256 i = index;
        while (level.length > 1) {
            uint256 sibling = i ^ 1;
            if (sibling < level.length) tmp[count++] = level[sibling];
            level = _next(level);
            i /= 2;
        }
        bytes32[] memory result = new bytes32[](count);
        for (uint256 k; k < count; ++k) {
            result[k] = tmp[k];
        }
        return result;
    }

    function _next(bytes32[] memory level) private pure returns (bytes32[] memory next) {
        next = new bytes32[]((level.length + 1) / 2);
        for (uint256 j; j < next.length; ++j) {
            next[j] =
                2 * j + 1 < level.length ? hashPair(level[2 * j], level[2 * j + 1]) : level[2 * j];
        }
    }
}
